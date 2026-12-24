namespace Ps1Recompiler.Runtime.Hardware;

public sealed class AudioSectorDecoder
{
    private const int GroupSize = 128;
    private readonly int[] positive = [0, 60, 115, 98];
    private readonly int[] negative = [0, 0, -52, -55];
    private readonly int[] recent = new int[2];
    private readonly int[] older = new int[2];
    private readonly List<int> left = [];
    private readonly List<int> right = [];
    private double phase;
    private int lastLeft;
    private int lastRight;

    public void Reset()
    {
        Array.Clear(recent);
        Array.Clear(older);
        phase = 0;
        lastLeft = 0;
        lastRight = 0;
    }

    public void Decode(byte[] sector, byte[] volumes, Action<int, int> output)
    {
        var coding = sector[19];
        var stereo = (coding & 1) != 0;
        var eightBit = (coding & 0x10) != 0;
        left.Clear();
        right.Clear();
        var units = 8;
        if (eightBit)
        {
            units = 4;
        }

        for (var group = 0; group < 18; group++)
        {
            for (var unit = 0; unit < units; unit++)
            {
                var channel = 0;
                var target = left;
                if (stereo && (unit & 1) != 0)
                {
                    channel = 1;
                    target = right;
                }

                DecodeUnit(sector.AsSpan(24 + group * GroupSize, GroupSize), unit, eightBit, channel, target);
            }
        }

        var other = right;
        if (!stereo)
        {
            other = left;
        }

        var step = 37800.0 / 44100;
        if ((coding & 4) != 0)
        {
            step /= 2;
        }

        Resample(other, step, volumes, output);
    }

    public void Mix(int first, int second, byte[] volumes, Action<int, int> output)
    {
        output(Math.Clamp((first * volumes[0] >> 7) + (second * volumes[3] >> 7), -0x8000, 0x7FFF),
            Math.Clamp((second * volumes[2] >> 7) + (first * volumes[1] >> 7), -0x8000, 0x7FFF));
    }

    private void DecodeUnit(ReadOnlySpan<byte> group, int unit, bool eightBit, int channel, List<int> target)
    {
        var header = group[4 + unit];
        var shift = header & 15;
        if (shift > 12)
        {
            shift = 9;
        }

        var filter = header >> 4 & 3;
        for (var index = 0; index < 28; index++)
        {
            int sample;
            if (eightBit)
            {
                sample = (short)(group[16 + index * 4 + unit] << 8) >> shift;
            }
            else
            {
                sample = (short)((group[16 + index * 4 + unit / 2] >> unit % 2 * 4 & 15) << 12) >> shift;
            }

            sample += recent[channel] * positive[filter] + older[channel] * negative[filter] + 32 >> 6;
            sample = Math.Clamp(sample, -0x8000, 0x7FFF);
            older[channel] = recent[channel];
            recent[channel] = sample;
            target.Add(sample);
        }
    }

    private void Resample(List<int> other, double step, byte[] volumes, Action<int, int> output)
    {
        while (phase < left.Count)
        {
            var index = (int)phase;
            var fraction = phase - index;
            var fromLeft = lastLeft;
            var fromRight = lastRight;
            if (index > 0)
            {
                fromLeft = left[index - 1];
                fromRight = other[index - 1];
            }

            Mix((int)(fromLeft + (left[index] - fromLeft) * fraction), (int)(fromRight + (other[index] - fromRight) * fraction), volumes, output);
            phase += step;
        }

        phase -= left.Count;
        lastLeft = left[^1];
        lastRight = other[^1];
    }
}
