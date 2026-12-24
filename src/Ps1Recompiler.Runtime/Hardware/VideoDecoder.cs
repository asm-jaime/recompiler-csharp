namespace Ps1Recompiler.Runtime.Hardware;

public sealed class VideoDecoder
{
    private readonly int[] zigzag =
    [
        0, 1, 5, 6, 14, 15, 27, 28, 2, 4, 7, 13, 16, 26, 29, 42, 3, 8, 12, 17, 25, 30, 41, 43, 9, 11, 18, 24, 31, 40, 44, 53,
        10, 19, 23, 32, 39, 45, 52, 54, 20, 22, 33, 38, 46, 51, 55, 60, 21, 34, 37, 47, 50, 56, 59, 61, 35, 36, 48, 49, 57, 58, 62, 63
    ];

    private readonly int[] order = new int[64];
    private readonly byte[] luminance = new byte[64];
    private readonly byte[] chrominance = new byte[64];
    private readonly short[] scale = new short[64];
    private readonly int[][] blocks = [new int[64], new int[64], new int[64], new int[64], new int[64], new int[64]];
    private readonly long[] intermediate = new long[64];
    private readonly List<ushort> input = [];
    private readonly Queue<uint> output = [];
    private readonly List<byte> bytes = [];
    private uint command;
    private int remaining;
    private int consumed;

    public VideoDecoder()
    {
        for (var index = 0; index < zigzag.Length; index++)
        {
            order[zigzag[index]] = index;
        }
    }

    public uint ReadStatus()
    {
        var status = (command >> 25 & 15) << 23 | (uint)(remaining - 1 & 0xFFFF);
        if (output.Count == 0)
        {
            status |= 0x80000000;
        }
        else
        {
            status |= 1 << 27;
        }

        if (remaining > 0)
        {
            status |= 1 << 29 | 1 << 28;
        }

        return status;
    }

    public void WriteControl(uint value)
    {
        if ((value & 0x80000000) != 0)
        {
            command = 0;
            remaining = 0;
            input.Clear();
            output.Clear();
        }
    }

    public void WriteData(uint value)
    {
        if (remaining == 0)
        {
            Begin(value);
            return;
        }

        input.Add((ushort)value);
        input.Add((ushort)(value >> 16));
        remaining--;
        if (remaining == 0)
        {
            Complete();
        }
    }

    public bool TryRead(out uint value)
    {
        while (output.Count == 0 && command >> 29 == 1 && DecodeNext())
        {
        }

        return output.TryDequeue(out value);
    }

    private void Begin(uint value)
    {
        if (command >> 29 == 1)
        {
            while (DecodeNext())
            {
            }
        }

        command = value;
        input.Clear();
        consumed = 0;
        remaining = (value >> 29) switch
        {
            1 => (int)value & 0xFFFF,
            2 => 16 + (int)(value & 1) * 16,
            3 => 32,
            _ => 0
        };
    }

    private void Complete()
    {
        switch (command >> 29)
        {
            case 2:
                for (var index = 0; index < 64; index++)
                {
                    luminance[index] = (byte)(input[index / 2] >> index % 2 * 8);
                    if ((command & 1) != 0)
                    {
                        chrominance[index] = (byte)(input[32 + index / 2] >> index % 2 * 8);
                    }
                }

                break;
            case 3:
                for (var index = 0; index < 64; index++)
                {
                    scale[index] = (short)input[index];
                }

                break;
        }
    }

    private bool DecodeNext()
    {
        var position = consumed;
        var format = command >> 27 & 3;
        if (format < 2)
        {
            if (!DecodeBlock(blocks[0], luminance, ref position))
            {
                return false;
            }

            consumed = position;
            WriteMonochrome(format);
            return true;
        }

        for (var index = 0; index < blocks.Length; index++)
        {
            var table = luminance;
            if (index < 2)
            {
                table = chrominance;
            }

            if (!DecodeBlock(blocks[index], table, ref position))
            {
                return false;
            }
        }

        consumed = position;
        WriteColor(format);
        return true;
    }

    private bool DecodeBlock(int[] block, byte[] table, ref int position)
    {
        while (position < input.Count && input[position] == 0xFE00)
        {
            position++;
        }

        if (position >= input.Count)
        {
            return false;
        }

        Array.Clear(block);
        var first = input[position++];
        var quantizer = first >> 10;
        var value = SignExtend(first) * table[0];
        if (quantizer == 0)
        {
            value = SignExtend(first) * 2;
        }

        var index = 0;
        while (true)
        {
            var target = order[index];
            if (quantizer == 0)
            {
                target = index;
            }

            block[target] = Math.Clamp(value, -0x400, 0x3FF);
            if (position >= input.Count)
            {
                return remaining == 0;
            }

            var next = input[position++];
            index += (next >> 10) + 1;
            if (index > 63)
            {
                break;
            }

            value = SignExtend(next) * table[index] * quantizer + 4 >> 3;
            if (quantizer == 0)
            {
                value = SignExtend(next) * 2;
            }
        }

        Transform(block);
        return true;
    }

    private int SignExtend(int value)
    {
        return value << 22 >> 22;
    }

    private void Transform(int[] block)
    {
        for (var x = 0; x < 8; x++)
        {
            for (var y = 0; y < 8; y++)
            {
                var sum = 0L;
                for (var tap = 0; tap < 8; tap++)
                {
                    sum += (long)block[tap * 8 + x] * scale[tap * 8 + y];
                }

                intermediate[y * 8 + x] = sum;
            }
        }

        for (var x = 0; x < 8; x++)
        {
            for (var y = 0; y < 8; y++)
            {
                var sum = 0L;
                for (var tap = 0; tap < 8; tap++)
                {
                    sum += intermediate[y * 8 + tap] * scale[tap * 8 + x];
                }

                var rounded = (int)((sum >> 32) + (sum >> 31 & 1));
                block[y * 8 + x] = Math.Clamp(rounded << 23 >> 23, -128, 127);
            }
        }
    }

    private byte Finish(int value)
    {
        value = Math.Clamp(value, -128, 127);
        if ((command & 1 << 26) == 0)
        {
            value ^= 0x80;
        }

        return (byte)value;
    }

    private void WriteMonochrome(uint format)
    {
        bytes.Clear();
        for (var index = 0; index < 64; index++)
        {
            var value = Finish(blocks[0][index]);
            if (format == 1)
            {
                bytes.Add(value);
            }
            else if ((index & 1) == 0)
            {
                bytes.Add((byte)(value >> 4));
            }
            else
            {
                bytes[^1] |= (byte)(value & 0xF0);
            }
        }

        Flush();
    }

    private void WriteColor(uint format)
    {
        bytes.Clear();
        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                var chroma = (y >> 1) * 8 + (x >> 1);
                var red = blocks[0][chroma];
                var blue = blocks[1][chroma];
                var light = blocks[2 + (y >> 3) * 2 + (x >> 3)][(y & 7) * 8 + (x & 7)];
                var first = Finish(light + (int)(1.402f * red));
                var second = Finish(light + (int)(-0.3437f * blue + -0.7143f * red));
                var third = Finish(light + (int)(1.772f * blue));
                if (format == 2)
                {
                    bytes.Add(first);
                    bytes.Add(second);
                    bytes.Add(third);
                    continue;
                }

                var pixel = first >> 3 | second >> 3 << 5 | third >> 3 << 10 | (int)(command >> 25 & 1) << 15;
                bytes.Add((byte)pixel);
                bytes.Add((byte)(pixel >> 8));
            }
        }

        Flush();
    }

    private void Flush()
    {
        for (var index = 0; index < bytes.Count; index += 4)
        {
            output.Enqueue((uint)(bytes[index] | bytes[index + 1] << 8 | bytes[index + 2] << 16 | bytes[index + 3] << 24));
        }
    }
}
