using System.Numerics;

namespace GenesisRecompiler.Host;

public sealed class WordLz
{
    private readonly (int First, int Prefix, int Width)[] distances =
    [
        (0, 0, 7), (4, 0x800, 8), (8, 0xC00, 9), (32, 0x1800, 10), (128, 0x3000, 11),
        (256, 0x4000, 12), (512, 0x5000, 13), (1024, 0x6000, 14), (2048, 0x7000, 15)
    ];

    public byte[] Decode(byte[] image, int offset, int length)
    {
        return Read(image, offset, length)?.Bytes ?? throw new InvalidDataException("Invalid packed stream.");
    }

    public sealed record StreamData(byte[] Bytes, int Consumed);

    public StreamData? Read(byte[] image, int offset, int length)
    {
        if (offset < 0 || length < 3 || offset > image.Length - length)
        {
            return null;
        }
        var position = offset;
        var limit = position + length;
        var output = new List<byte>();
        uint bits = 0;
        var available = 0;
        int Peek()
        {
            if (available < 16)
            {
                if (position + 2 > limit)
                {
                    return -1;
                }
                bits = (bits << 16) | (uint)(image[position] | image[position + 1] << 8);
                available += 16;
                position += 2;
            }
            return (ushort)(bits >> (available - 16));
        }

        var next = Peek();
        while (position < limit)
        {
            var flags = image[position++];
            for (var flag = 128; flag > 0; flag >>= 1)
            {
                if ((flags & flag) != 0)
                {
                    if (position == limit || output.Count == 65536)
                    {
                        return null;
                    }
                    output.Add(image[position++]);
                    continue;
                }
                var zeros = Math.Min(7, BitOperations.LeadingZeroCount((uint)next) - 16);
                var count = zeros switch
                {
                    7 => 128 + ((next >> 2) & 127),
                    _ => next >> (15 - zeros * 2)
                };
                if (count == 255)
                {
                    return new StreamData(output.ToArray(), position - offset);
                }
                available -= Math.Min(13, zeros * 2);
                var window = Peek();
                if (window < 0)
                {
                    return null;
                }
                window &= 0x7FFF;
                var code = distances.Length - 1;
                while (distances[code].Prefix > window)
                {
                    code--;
                }
                var (first, prefix, width) = distances[code];
                var distance = first + ((window - prefix) >> (16 - width)) + 1;
                available -= width;
                next = Peek();
                if (next < 0 || distance > output.Count || output.Count + count + 1 > 65536)
                {
                    return null;
                }
                for (var copied = 0; copied <= count; copied++)
                {
                    output.Add(output[^distance]);
                }
            }
        }
        return null;
    }

    public byte[] Encode(byte[] data, ReadOnlySpan<byte> original)
    {
        var output = new List<byte>();
        var words = new List<int>();
        var bits = 0;
        void Reserve()
        {
            words.Add(output.Count);
            output.Add(0);
            output.Add(0);
        }
        void Write(int value, int length)
        {
            for (var bit = length - 1; bit >= 0; bit--)
            {
                if (bits == words.Count * 16)
                {
                    Reserve();
                }
                var shift = 15 - bits % 16;
                output[words[bits / 16] + shift / 8] |= (byte)(((value >> bit) & 1) << (shift % 8));
                bits++;
            }
        }

        Reserve();
        var last = new Dictionary<int, int>();
        var previous = new int[data.Length];
        var position = 0;
        var control = 0;
        for (var operation = 0; ; operation++)
        {
            if (operation % 8 == 0)
            {
                control = output.Count;
                output.Add(0);
            }
            if (position == data.Length)
            {
                Write(127, 14);
                if (bits <= (words.Count - 1) * 16 && words[^1] + 2 <= original.Length)
                {
                    output[words[^1]] = original[words[^1]];
                    output[words[^1] + 1] = original[words[^1] + 1];
                }
                return output.ToArray();
            }
            var best = 1;
            var distance = 0;
            int Key(int index) => (data[index] << 8) | data[index + 1];
            if (position + 1 < data.Length && last.TryGetValue(Key(position), out var candidate))
            {
                var maximum = Math.Min(255, data.Length - position);
                while (candidate >= 0 && position - candidate <= 4096 && best < maximum)
                {
                    var length = 2;
                    while (length < maximum && data[position + length] == data[candidate + length])
                    {
                        length++;
                    }
                    if (length > best)
                    {
                        best = length;
                        distance = position - candidate - 1;
                    }
                    candidate = previous[candidate];
                }
            }
            if (best == 1)
            {
                output[control] |= (byte)(128 >> (operation % 8));
                output.Add(data[position]);
            }
            else
            {
                var count = best - 1;
                if (count >= 128)
                {
                    Write(count - 128, 14);
                }
                else
                {
                    Write(count, 1 + 2 * BitOperations.Log2((uint)count));
                }
                var (first, prefix, width) = distances.Last(item => item.First <= distance);
                Write((prefix >> (16 - width)) + distance - first, width - 1);
                while (bits + 16 > words.Count * 16)
                {
                    Reserve();
                }
            }
            for (var index = position; index < position + best && index + 1 < data.Length; index++)
            {
                var key = Key(index);
                previous[index] = last.GetValueOrDefault(key, -1);
                last[key] = index;
            }
            position += best;
        }
    }
}
