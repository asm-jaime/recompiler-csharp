namespace NesRecompiler.Runtime;

internal sealed class AudioUnit
{
    private readonly int cpuRate;
    private const int SampleRate = 48000;
    private readonly byte[] lengths = [
        10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14,
        12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30];
    private readonly int[] noisePeriods = [4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068];
    private readonly Voice[] channels = [new(), new(), new(), new()];
    private readonly short[] samples = new short[1024];
    private int sampleCount;
    private int sampleClock;
    private int sequence;
    private int linear;
    private bool reloadLinear;
    private int shift = 1;
    public DeltaModulation Delta { get; } = new();
    public byte? FrameCounterMode { get; private set; }
    private bool FiveSteps => FrameCounterMode is >= 0x80;
    private bool InterruptInhibited => FrameCounterMode is 0x40 or 0xC0;
    private double average;
    private double filtered;

    public AudioUnit(int cpuRate)
    {
        this.cpuRate = cpuRate;
        channels[2].Phase = 15;
    }

    private bool frameInterrupt;
    public bool Interrupt => frameInterrupt || Delta.Interrupt;
    public ReadOnlySpan<short> Samples => samples.AsSpan(0, sampleCount);

    public void BeginFrame() => sampleCount = 0;

    public void SoftReset()
    {
        Write(0x4015, 0);
        frameInterrupt = false;
        sequence = 0;
        Delta.SoftReset();
    }

    public void Write(ushort address, byte value)
    {
        switch (address)
        {
            case >= 0x4010 and <= 0x4013:
                Delta.Write(address, value);
                return;
            case 0x4015:
                Delta.Write(address, value);
                for (var index = 0; index < channels.Length; index++)
                {
                    var voice = channels[index];
                    voice.Enabled = (value & (1 << index)) != 0;
                    if (!voice.Enabled)
                    {
                        voice.Length = 0;
                    }
                }
                return;
            case 0x4017:
                sequence = 0;
                FrameCounterMode = (byte)(value & 0xC0);
                if (InterruptInhibited)
                {
                    frameInterrupt = false;
                }
                if (FiveSteps)
                {
                    QuarterFrame();
                    HalfFrame();
                }
                return;
            case >= 0x4010:
                return;
        }

        var number = (address >> 2) & 3;
        var channel = channels[number];
        switch (address & 3)
        {
            case 0:
                channel.Control = value;
                break;
            case 1:
                channel.Sweep = value;
                channel.SweepReload = true;
                break;
            case 2:
                channel.Timer = (channel.Timer & 0x700) | value;
                break;
            case 3:
                channel.Timer = (channel.Timer & 255) | ((value & 7) << 8);
                if (channel.Enabled)
                {
                    channel.Length = lengths[value >> 3];
                }
                if (number < 2)
                {
                    channel.Phase = 0;
                }
                if (number == 2)
                {
                    reloadLinear = true;
                }
                channel.StartEnvelope = true;
                break;
        }
    }

    public byte ReadStatus()
    {
        byte status = 0;
        for (var number = 0; number < 4; number++)
        {
            if (channels[number].Length > 0)
            {
                status |= (byte)(1 << number);
            }
        }
        if (Delta.Interrupt)
        {
            status |= 128;
        }
        if (Delta.Active)
        {
            status |= 16;
        }
        if (frameInterrupt)
        {
            status |= 0x40;
            frameInterrupt = false;
        }
        return status;
    }

    public void Clock()
    {
        Delta.Clock();
        sequence++;
        if (sequence is 7457 or 14913 or 22371 || (!FiveSteps && sequence == 29829) || (FiveSteps && sequence == 37281))
        {
            QuarterFrame();
            if (sequence is 14913 or 29829 or 37281)
            {
                HalfFrame();
            }
        }
        if (!FiveSteps && sequence == 29829 && !InterruptInhibited)
        {
            frameInterrupt = true;
        }
        if ((!FiveSteps && sequence == 29830) || sequence == 37282)
        {
            sequence = 0;
        }
        for (var index = 0; index < 2; index++)
        {
            var pulse = channels[index];
            if (--pulse.Divider <= 0)
            {
                pulse.Divider = (pulse.Timer + 1) * 2;
                pulse.Phase = (pulse.Phase + 1) & 7;
            }
        }
        var triangle = channels[2];
        if (--triangle.Divider <= 0)
        {
            triangle.Divider = triangle.Timer + 1;
            if (linear > 0 && triangle.Length > 0 && triangle.Timer > 1)
            {
                triangle.Phase = (triangle.Phase + 1) & 31;
            }
        }
        var noise = channels[3];
        if (--noise.Divider <= 0)
        {
            noise.Divider = noisePeriods[noise.Timer & 15];
            var tap = 1;
            if ((noise.Timer & 128) != 0)
            {
                tap = 6;
            }
            shift = (shift >> 1) | (((shift ^ (shift >> tap)) & 1) << 14);
        }

        sampleClock += SampleRate;
        if (sampleClock >= cpuRate)
        {
            sampleClock -= cpuRate;
            if (sampleCount < samples.Length)
            {
                samples[sampleCount++] = Mix();
            }
        }
    }

    private void QuarterFrame()
    {
        foreach (var channel in channels)
        {
            channel.Envelope();
        }
        var control = channels[2].Control;
        if (reloadLinear)
        {
            linear = control & 127;
        }
        else if (linear > 0)
        {
            linear--;
        }
        reloadLinear &= (control & 128) != 0;
    }

    private void HalfFrame()
    {
        for (var index = 0; index < 4; index++)
        {
            var channel = channels[index];
            var halt = 0x20;
            if (index == 2)
            {
                halt = 0x80;
            }
            if (channel.Length > 0 && (channel.Control & halt) == 0)
            {
                channel.Length--;
            }
            if (index < 2)
            {
                channel.ClockSweep(index);
            }
        }
    }

    private short Mix()
    {
        var pulses = channels[0].Pulse(0) + channels[1].Pulse(1);
        var phase = channels[2].Phase;
        var triangle = Math.Abs(phase - 15);
        if (phase > 15)
        {
            triangle--;
        }
        var noise = 0;
        if ((shift & 1) == 0 && channels[3].Length > 0)
        {
            noise = channels[3].Volume;
        }
        var tnd = triangle / 8227.0 + noise / 12241.0 + Delta.Output / 22638.0;
        var signal = 95.88 * pulses / (8128 + 100 * pulses) + 159.79 * tnd / (1 + 100 * tnd);
        average += (signal - average) * 0.012;
        filtered += (signal - average - filtered) * 0.72;
        return (short)Math.Clamp(filtered * 42000, short.MinValue, short.MaxValue);
    }

    private sealed class Voice
    {
        public bool Enabled;
        public byte Control;
        public byte Sweep;
        public bool SweepReload;
        public int Timer;
        public int Divider;
        public int Phase;
        public int Length;
        public bool StartEnvelope;
        private int sweepDivider;
        private int envelopeDivider;
        private int decay;

        public int Volume => (Control & 16) switch
        {
            0 => decay,
            _ => Control & 15
        };

        public void Envelope()
        {
            if (StartEnvelope)
            {
                StartEnvelope = false;
                decay = 15;
                envelopeDivider = Control & 15;
            }
            else if (envelopeDivider > 0)
            {
                envelopeDivider--;
            }
            else
            {
                envelopeDivider = Control & 15;
                if (decay > 0)
                {
                    decay--;
                }
                else if ((Control & 32) != 0)
                {
                    decay = 15;
                }
            }
        }

        private int Target(int index)
        {
            var delta = Timer >> (Sweep & 7);
            if ((Sweep & 8) != 0)
            {
                return Timer - delta - 1 + index;
            }
            return Timer + delta;
        }

        public void ClockSweep(int index)
        {
            var target = Target(index);
            if (sweepDivider == 0 && Timer >= 8 && target is >= 0 and < 2048 && (Sweep & 128) != 0 && (Sweep & 7) != 0)
            {
                Timer = target;
            }
            if (sweepDivider == 0 || SweepReload)
            {
                sweepDivider = (Sweep >> 4) & 7;
                SweepReload = false;
            }
            else
            {
                sweepDivider--;
            }
        }

        public int Pulse(int index)
        {
            if (Length == 0 || Timer < 8 || Target(index) >= 2048)
            {
                return 0;
            }
            var pattern = (Control >> 6) switch
            {
                0 => 0x02,
                1 => 0x06,
                2 => 0x1E,
                _ => 0xF9
            };
            return Volume * ((pattern >> Phase) & 1);
        }
    }
}
