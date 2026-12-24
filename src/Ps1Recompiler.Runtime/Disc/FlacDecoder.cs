namespace Ps1Recompiler.Runtime.Disc;

public sealed class FlacDecoder(byte[] source)
{
    private readonly BigEndianBits bits = new(source);

    public int Decode(byte[] output)
    {
        var position = 0;
        while (position < output.Length)
        {
            var channels = Frame();
            var length = channels[0].Length;
            for (var index = 0; index < length && position < output.Length; index++)
            {
                foreach (var channel in channels)
                {
                    output[position++] = (byte)(channel[index] >> 8);
                    output[position++] = (byte)channel[index];
                }
            }
        }

        return bits.BytePosition;
    }

    private int[][] Frame()
    {
        if (bits.Read(14) != 0x3FFE)
        {
            throw new InvalidDataException("Expected a FLAC frame.");
        }

        bits.Read(2);
        var sizeCode = (int)bits.Read(4);
        var rateCode = (int)bits.Read(4);
        var assignment = (int)bits.Read(4);
        bits.Read(4);
        var lead = bits.Read(8);
        for (var mask = 0x40u; lead >= 0xC0 && (lead & mask) != 0; mask >>= 1)
        {
            bits.Read(8);
        }

        var size = sizeCode switch
        {
            1 => 192,
            >= 2 and <= 5 => 576 << sizeCode - 2,
            6 => (int)bits.Read(8) + 1,
            7 => (int)bits.Read(16) + 1,
            _ => 256 << sizeCode - 8
        };
        switch (rateCode)
        {
            case 12:
                bits.Read(8);
                break;
            case 13 or 14:
                bits.Read(16);
                break;
        }

        bits.Read(8);
        var channels = new int[2][];
        for (var index = 0; index < 2; index++)
        {
            var width = 16;
            if (assignment is 8 or 10 && index == 1 || assignment == 9 && index == 0)
            {
                width = 17;
            }

            channels[index] = Subframe(size, width);
        }

        bits.Align();
        bits.Read(16);
        Join(channels, assignment);
        return channels;
    }

    private void Join(int[][] channels, int assignment)
    {
        var first = channels[0];
        var second = channels[1];
        for (var index = 0; index < first.Length; index++)
        {
            switch (assignment)
            {
                case 8:
                    second[index] = first[index] - second[index];
                    break;
                case 9:
                    first[index] += second[index];
                    break;
                case 10:
                    var side = second[index];
                    var middle = first[index] << 1 | side & 1;
                    first[index] = middle + side >> 1;
                    second[index] = middle - side >> 1;
                    break;
            }
        }
    }

    private int[] Subframe(int size, int width)
    {
        bits.Read(1);
        var type = (int)bits.Read(6);
        var wasted = 0;
        if (bits.Read(1) != 0)
        {
            wasted = bits.ReadUnary() + 1;
            width -= wasted;
        }

        var samples = new int[size];
        switch (type)
        {
            case 0:
                Array.Fill(samples, bits.ReadSigned(width));
                break;
            case 1:
                for (var index = 0; index < size; index++)
                {
                    samples[index] = bits.ReadSigned(width);
                }

                break;
            case >= 8 and <= 12:
                Fixed(samples, type - 8, width);
                break;
            case >= 32:
                Linear(samples, type - 31, width);
                break;
            default:
                throw new InvalidDataException($"FLAC subframe type {type} is reserved.");
        }

        for (var index = 0; wasted > 0 && index < size; index++)
        {
            samples[index] <<= wasted;
        }

        return samples;
    }

    private void Fixed(int[] samples, int order, int width)
    {
        Warmup(samples, order, width);
        Residual(samples, order);
        int[] coefficients = order switch
        {
            0 => [],
            1 => [1],
            2 => [2, -1],
            3 => [3, -3, 1],
            _ => [4, -6, 4, -1]
        };
        Predict(samples, coefficients, 0);
    }

    private void Linear(int[] samples, int order, int width)
    {
        Warmup(samples, order, width);
        var precision = (int)bits.Read(4) + 1;
        var shift = bits.ReadSigned(5);
        var coefficients = new int[order];
        for (var index = 0; index < order; index++)
        {
            coefficients[index] = bits.ReadSigned(precision);
        }

        Residual(samples, order);
        Predict(samples, coefficients, shift);
    }

    private void Warmup(int[] samples, int order, int width)
    {
        for (var index = 0; index < order; index++)
        {
            samples[index] = bits.ReadSigned(width);
        }
    }

    private void Predict(int[] samples, int[] coefficients, int shift)
    {
        for (var index = coefficients.Length; index < samples.Length; index++)
        {
            var sum = 0L;
            for (var tap = 0; tap < coefficients.Length; tap++)
            {
                sum += (long)coefficients[tap] * samples[index - 1 - tap];
            }

            samples[index] += (int)(sum >> shift);
        }
    }

    private void Residual(int[] samples, int order)
    {
        var parameterBits = 4 + (int)bits.Read(2);
        var partitions = 1 << (int)bits.Read(4);
        var index = order;
        for (var partition = 1; partition <= partitions; partition++)
        {
            var end = samples.Length / partitions * partition;
            var parameter = (int)bits.Read(parameterBits);
            if (parameter == (1 << parameterBits) - 1)
            {
                var raw = (int)bits.Read(5);
                for (; index < end; index++)
                {
                    samples[index] = bits.ReadSigned(raw);
                }

                continue;
            }

            for (; index < end; index++)
            {
                var value = (uint)bits.ReadUnary() << parameter | bits.Read(parameter);
                samples[index] = (int)(value >> 1) ^ -(int)(value & 1);
            }
        }
    }
}
