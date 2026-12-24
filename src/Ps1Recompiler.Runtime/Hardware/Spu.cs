namespace Ps1Recompiler.Runtime.Hardware;

public sealed class Spu
{
    public const int CyclesPerSample = 768;
    private const int BatchSize = 32;
    private const int MemorySize = 0x80000;
    private readonly byte[] memory = new byte[MemorySize];
    private readonly ushort[] registers = new ushort[512];
    private readonly SpuVoice[] voices = new SpuVoice[24];
    private readonly Reverb reverb;
    private readonly Scheduler scheduler;
    private readonly Interrupts interrupts;
    private readonly Queue<(int Left, int Right)> discAudio = [];
    private readonly List<short> output = [];
    private long generated;
    private int transferAddress;
    private int captureOffset;
    private uint ended;
    private uint noiseMask;
    private uint reverbMask;
    private bool interruptFlag;
    private int noise = 1;
    private int noiseTimer;

    public Spu(Scheduler scheduler, Interrupts interrupts)
    {
        this.scheduler = scheduler;
        this.interrupts = interrupts;
        reverb = new Reverb(memory, registers);
        for (var index = 0; index < voices.Length; index++)
        {
            voices[index] = new SpuVoice(memory, registers, index * 8);
        }

        scheduler.Bind(Activity.Sound, Tick);
        scheduler.After(Activity.Sound, CyclesPerSample * BatchSize);
    }

    private ushort Control => registers[0xD5];

    private int InterruptAddress => registers[0xD2] * 8;

    public short[] TakeSamples()
    {
        var samples = output.ToArray();
        output.Clear();
        return samples;
    }

    public void QueueDiscAudio(int left, int right)
    {
        if (discAudio.Count < 44100)
        {
            discAudio.Enqueue((left, right));
        }
    }

    public ushort Read(uint offset)
    {
        CatchUp();
        var index = (int)(offset >> 1) & 511;
        return index switch
        {
            < 0xC0 when index % 8 == 6 => (ushort)voices[index / 8].Level,
            0xCE => (ushort)ended,
            0xCF => (ushort)(ended >> 16),
            0xD4 => ReadMemory(),
            0xD7 => ReadStatus(),
            0xDC => registers[0xC0],
            0xDD => registers[0xC1],
            _ => registers[index]
        };
    }

    public void Write(uint offset, ushort value)
    {
        CatchUp();
        var index = (int)(offset >> 1) & 511;
        registers[index] = value;
        switch (index)
        {
            case < 0xC0 when index % 8 == 6:
                voices[index / 8].Level = (short)value;
                break;
            case < 0xC0 when index % 8 == 7:
                voices[index / 8].SetRepeat(value * 8);
                break;
            case 0xC4 or 0xC5:
                KeyOn((uint)value << (index - 0xC4) * 16);
                break;
            case 0xC6 or 0xC7:
                KeyOff((uint)value << (index - 0xC6) * 16);
                break;
            case 0xCA or 0xCB:
                noiseMask = (uint)(registers[0xCA] | registers[0xCB] << 16);
                break;
            case 0xCC or 0xCD:
                reverbMask = (uint)(registers[0xCC] | registers[0xCD] << 16);
                break;
            case 0xD1:
                reverb.Restart(value * 8);
                break;
            case 0xD3:
                transferAddress = value * 8;
                break;
            case 0xD4:
                WriteMemory(value);
                break;
            case 0xD5:
                if ((value & 0x40) == 0)
                {
                    interruptFlag = false;
                }

                break;
        }
    }

    public void WriteMemory(ushort value)
    {
        Watch(transferAddress);
        memory[transferAddress] = (byte)value;
        memory[transferAddress + 1] = (byte)(value >> 8);
        transferAddress = transferAddress + 2 & MemorySize - 1;
    }

    public ushort ReadMemory()
    {
        Watch(transferAddress);
        var value = (ushort)(memory[transferAddress] | memory[transferAddress + 1] << 8);
        transferAddress = transferAddress + 2 & MemorySize - 1;
        return value;
    }

    private void Tick()
    {
        CatchUp();
        scheduler.After(Activity.Sound, CyclesPerSample * BatchSize);
    }

    private ushort ReadStatus()
    {
        var status = Control & 0x3F | (Control & 0x20) << 2;
        if (interruptFlag)
        {
            status |= 0x40;
        }

        if (captureOffset >= 0x200)
        {
            status |= 0x800;
        }

        return (ushort)status;
    }

    private void KeyOn(uint mask)
    {
        for (var index = 0; index < voices.Length; index++)
        {
            if ((mask >> index & 1) != 0)
            {
                voices[index].Start();
                ended &= ~(1u << index);
            }
        }
    }

    private void KeyOff(uint mask)
    {
        for (var index = 0; index < voices.Length; index++)
        {
            if ((mask >> index & 1) != 0)
            {
                voices[index].Release();
            }
        }
    }

    private void Watch(int address)
    {
        if ((address & ~7) == InterruptAddress)
        {
            RequestInterrupt();
        }
    }

    private void RequestInterrupt()
    {
        if ((Control & 0x8040) == 0x8040 && !interruptFlag)
        {
            interruptFlag = true;
            interrupts.Request(InterruptSource.Sound);
        }
    }

    private void CatchUp()
    {
        var target = scheduler.Now / CyclesPerSample;
        for (; generated < target; generated++)
        {
            Generate();
        }
    }

    private void Generate()
    {
        AdvanceNoise();
        var left = 0;
        var right = 0;
        var wetLeft = 0;
        var wetRight = 0;
        var modulation = (uint)(registers[0xC8] | registers[0xC9] << 16);
        var previous = 0;
        var watch = -1;
        if ((Control & 0x8040) == 0x8040 && !interruptFlag)
        {
            watch = InterruptAddress;
        }

        for (var index = 0; index < voices.Length; index++)
        {
            var voice = voices[index];
            var modulated = index > 0 && (modulation >> index & 1) != 0;
            if (voice.Advance(modulated, previous, (noiseMask >> index & 1) != 0, (short)noise, watch))
            {
                RequestInterrupt();
            }

            if (voice.TakeEnded())
            {
                ended |= 1u << index;
            }

            previous = voice.Output;
            left += voice.Left;
            right += voice.Right;
            if ((reverbMask >> index & 1) != 0)
            {
                wetLeft += voice.Left;
                wetRight += voice.Right;
            }

            if (index is 1 or 3)
            {
                Capture(0x800 + (index >> 1) * 0x400, voice.Output, watch);
            }
        }

        if ((Control & 0x4000) == 0)
        {
            left = 0;
            right = 0;
        }

        discAudio.TryDequeue(out var disc);
        Capture(0, disc.Left, watch);
        Capture(0x400, disc.Right, watch);
        captureOffset = captureOffset + 2 & 0x3FF;
        if ((Control & 1) != 0)
        {
            var discLeft = disc.Left * (short)registers[0xD8] >> 15;
            var discRight = disc.Right * (short)registers[0xD9] >> 15;
            left += discLeft;
            right += discRight;
            if ((Control & 4) != 0)
            {
                wetLeft += discLeft;
                wetRight += discRight;
            }
        }

        reverb.Process(Clamp(wetLeft), Clamp(wetRight), (Control & 0x80) != 0);
        left = Clamp(left + reverb.Left);
        right = Clamp(right + reverb.Right);
        output.Add((short)Clamp(left * MainVolume(registers[0xC0]) >> 15));
        output.Add((short)Clamp(right * MainVolume(registers[0xC1]) >> 15));
    }

    private void Capture(int area, int value, int watch)
    {
        var address = area + captureOffset;
        memory[address] = (byte)value;
        memory[address + 1] = (byte)(value >> 8);
        if ((address & ~7) == watch)
        {
            RequestInterrupt();
        }
    }

    private int MainVolume(ushort value)
    {
        if ((value & 0x8000) != 0)
        {
            return 0x7FFF;
        }

        return (short)(value << 1);
    }

    private int Clamp(int value)
    {
        return Math.Clamp(value, -0x8000, 0x7FFF);
    }

    private void AdvanceNoise()
    {
        noiseTimer -= 4 + (Control >> 8 & 3);
        if (noiseTimer >= 0)
        {
            return;
        }

        noiseTimer += 0x20000 >> (Control >> 10 & 15);
        if (noiseTimer < 0)
        {
            noiseTimer += 0x20000 >> (Control >> 10 & 15);
        }

        var parity = noise >> 15 ^ noise >> 12 ^ noise >> 11 ^ noise >> 10 ^ 1;
        noise = (noise << 1 | parity & 1) & 0xFFFF;
    }
}
