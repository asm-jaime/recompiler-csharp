namespace Ps1Recompiler.Runtime.Hardware;

public sealed class SpuVoice(byte[] memory, ushort[] registers, int first)
{
    private enum Phase
    {
        Off,
        Attack,
        Decay,
        Sustain,
        Release
    }

    private readonly int[] positive = [0, 60, 115, 98, 122];
    private readonly int[] negative = [0, 0, -52, -55, -60];
    private readonly int[] samples = new int[31];
    private Phase phase;
    private int address;
    private int repeat;
    private bool repeatFixed;
    private int counter;
    private int recent;
    private int older;
    private int wait;
    private bool ended;
    private bool blockLoaded;

    public int Level { get; set; }

    public int Output { get; private set; }

    public int Left { get; private set; }

    public int Right { get; private set; }

    public void Start()
    {
        address = registers[first + 3] * 8;
        repeat = address;
        repeatFixed = false;
        counter = 0;
        recent = 0;
        older = 0;
        Level = 0;
        wait = 0;
        blockLoaded = false;
        Array.Clear(samples);
        phase = Phase.Attack;
    }

    public void Release()
    {
        if (phase != Phase.Off)
        {
            phase = Phase.Release;
            wait = 0;
        }
    }

    public void SetRepeat(int value)
    {
        repeat = value;
        repeatFixed = true;
    }

    public bool TakeEnded()
    {
        var value = ended;
        ended = false;
        return value;
    }

    public bool Advance(bool modulated, int previous, bool useNoise, int noise, int watch)
    {
        if (phase == Phase.Off)
        {
            Output = 0;
            Left = 0;
            Right = 0;
            return false;
        }

        var reached = false;
        if (!blockLoaded)
        {
            reached = LoadBlock(watch);
        }

        var value = noise;
        if (!useNoise)
        {
            value = Interpolate();
        }

        Output = value * Level >> 15;
        Left = Output * Volume(registers[first]) >> 15;
        Right = Output * Volume(registers[first + 1]) >> 15;
        AdvanceEnvelope();
        var step = (int)registers[first + 2];
        if (modulated)
        {
            step = (short)step * (previous + 0x8000) >> 15 & 0xFFFF;
        }

        counter += Math.Min(step, 0x4000);
        if (counter >> 12 >= 28)
        {
            counter -= 28 << 12;
            Next();
        }

        return reached;
    }

    private int Volume(ushort value)
    {
        if ((value & 0x8000) != 0)
        {
            return 0x7FFF;
        }

        return (short)(value << 1);
    }

    private int Interpolate()
    {
        var index = counter >> 12;
        var fraction = (counter >> 4 & 255) / 256f;
        var rest = 1 - fraction;
        var oldest = rest * rest * rest;
        var newest = fraction * fraction * fraction;
        var second = 3 * newest - 6 * fraction * fraction + 4;
        var third = 3 * oldest - 6 * rest * rest + 4;
        return (int)((oldest * samples[index] + second * samples[index + 1] + third * samples[index + 2] + newest * samples[index + 3]) / 6);
    }

    private bool LoadBlock(int watch)
    {
        blockLoaded = true;
        var header = memory[address];
        var flags = memory[address + 1];
        if ((flags & 4) != 0 && !repeatFixed)
        {
            repeat = address;
        }

        samples[0] = samples[28];
        samples[1] = samples[29];
        samples[2] = samples[30];
        var shift = header & 15;
        if (shift > 12)
        {
            shift = 9;
        }

        var filter = Math.Min(4, header >> 4 & 7);
        for (var index = 0; index < 28; index++)
        {
            var nibble = memory[address + 2 + index / 2] >> index % 2 * 4 & 15;
            var sample = (short)(nibble << 12) >> shift;
            sample += recent * positive[filter] + older * negative[filter] + 32 >> 6;
            sample = Math.Clamp(sample, -0x8000, 0x7FFF);
            older = recent;
            recent = sample;
            samples[index + 3] = sample;
        }

        return watch >= address && watch < address + 16;
    }

    private void Next()
    {
        var flags = memory[address + 1];
        blockLoaded = false;
        address = address + 16 & 0x7FFF0;
        if ((flags & 1) == 0)
        {
            return;
        }

        ended = true;
        address = repeat & 0x7FFF0;
        if ((flags & 2) == 0)
        {
            Level = 0;
            phase = Phase.Off;
        }
    }

    private void AdvanceEnvelope()
    {
        if (wait > 0)
        {
            wait--;
            return;
        }

        var settings = (uint)(registers[first + 4] | registers[first + 5] << 16);
        switch (phase)
        {
            case Phase.Attack:
                Change((int)(settings >> 8 & 127), false, (settings & 0x8000) != 0);
                if (Level >= 0x7FFF)
                {
                    Level = 0x7FFF;
                    phase = Phase.Decay;
                    wait = 0;
                }

                break;
            case Phase.Decay:
                Change((int)(settings >> 4 & 15) << 2, true, true);
                if (Level <= ((int)(settings & 15) + 1) * 0x800)
                {
                    phase = Phase.Sustain;
                    wait = 0;
                }

                break;
            case Phase.Sustain:
                Change((int)(settings >> 22 & 127), (settings & 0x40000000) != 0, (settings & 0x80000000) != 0);
                break;
            case Phase.Release:
                Change((int)(settings >> 16 & 31) << 2, true, (settings & 0x200000) != 0);
                if (Level == 0)
                {
                    phase = Phase.Off;
                }

                break;
        }
    }

    private void Change(int rate, bool decreasing, bool exponential)
    {
        var shift = rate >> 2;
        var step = 7 - (rate & 3);
        if (decreasing)
        {
            step = -8 + (rate & 3);
        }

        var cycles = 1 << Math.Max(0, shift - 11);
        step <<= Math.Max(0, 11 - shift);
        if (exponential && !decreasing && Level > 0x6000)
        {
            cycles *= 4;
        }

        if (exponential && decreasing)
        {
            step = step * Level >> 15;
        }

        wait = cycles - 1;
        Level = Math.Clamp(Level + step, 0, 0x7FFF);
    }
}
