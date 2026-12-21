namespace NesRecompiler.Runtime;

public interface IProgramData
{
    void Install(DendyConsole console);
}

public sealed partial class DendyConsole : IConsoleBus
{
    public const int FirstFrameCycles = 27392;
    public const int CyclesPerFrame = 35464;
    private readonly NromBus memory;
    private readonly PictureUnit picture;
    private readonly ReadOnlyMemory<byte> original;
    private byte[]? data;
    private readonly AudioUnit audio;
    private readonly bool ntsc;
    private bool strobe;
    private int keyboardRow;
    private bool keyboardUpper;
    public SuborKeys Keys { get; set; }
    private byte firstShift;
    private byte secondShift;
    private byte openBus;
    private byte? dmaPage;
    private long nextFrame = FirstFrameCycles;
    private int startupFrame;
    private int resetDotPhase;
    private long resetBoundary = -1;
    private bool resetPending;
    private sealed class ResetBoundaryReached : Exception;

    public static DendyConsole PowerOn(NromCartridge cartridge, bool ntsc = false)
    {
        var console = new DendyConsole(cartridge, ntsc);
        console.picture.InitializePalette();
        return console;
    }

    public DendyConsole(NromCartridge cartridge, bool ntsc = false)
    {
        this.ntsc = ntsc;
        audio = new AudioUnit(CpuRate);
        original = cartridge.ProgramRom;
        memory = new NromBus(cartridge);
        ProgramRam = new byte[cartridge.ProgramRamSize];
        picture = new PictureUnit(cartridge, memory.Mapper, ntsc);
        if (cartridge.HasSuborKeyboard)
        {
            Keys = SuborKeys.Parse("-");
        }
        if (!cartridge.Trainer.IsEmpty)
        {
            cartridge.Trainer.Span.CopyTo(ProgramRam.AsSpan(0x1000));
        }
        Cpu = new RecompiledMachine(this, new CpuState(cartridge.ResetVector, 0xFD, 0, 0, 0, 0x24));
    }

    public string RegionName => ntsc switch { true => "NTSC", false => "Dendy" };
    private int CpuRate => ntsc switch { true => 1789773, false => 1773448 };
    public double NominalCyclesPerFrame => ntsc switch { true => 29780.5, false => CyclesPerFrame };
    public double FrameSeconds => NominalCyclesPerFrame / CpuRate;
    public RecompiledMachine Cpu { get; }
    internal ReadOnlySpan<byte> WorkRam => memory.WorkRam;
    internal CartridgeMapper? Mapper => memory.Mapper;
    internal PictureUnit Picture => picture;
    public long Cycles { get; private set; } = 7;
    public int Frame { get; private set; }
    public long LastFrameCycle { get; private set; }
    public bool ResetPressed { get; set; }
    public byte PlayerOne { get; set; }
    public byte PlayerTwo { get; set; }
    public byte[] ProgramRam { get; }
    public Action<BusAccess>? UnmappedWrite { get; set; }
    private int RamBase => (memory.Mapper?.RamBank ?? 0) * 8192;
    internal bool CanFetchProgramRam => ProgramRam.Length >= RamBase + 8192 &&
        memory.Mapper?.RamEnabled != false && memory.Mapper is not Mmc1 { StableRam: false };
    public Action<TileSample>? TileSampled
    {
        get => picture.Sampled;
        set => picture.Sampled = value;
    }
    public void DefineCharacters(ReadOnlySpan<byte> source) => picture.DefineCharacters(source);
    public GraphicsOverrides Graphics => picture.Graphics;
    public byte SpriteAddress => picture.SpriteAddress;
    public bool SpriteWritesEnabled => picture.SpriteWritesEnabled;
    public byte[] Pixels => picture.Pixels;
    public ReadOnlySpan<short> Samples => audio.Samples;
    internal DeltaModulation Delta => audio.Delta;
    internal byte? FrameCounterMode => audio.FrameCounterMode;
    public bool IrqAsserted => audio.Interrupt || memory.Mapper is { Interrupt: true };
    public string ImageSha256 => memory.ImageSha256;
    public bool IsProgramRom(ushort address) => memory.IsProgramRom(address) &&
        (memory.Mapper is not Mmc5 banks || banks.HighRamOffset(address) is null);
    public int ProgramOffset(ushort address) => memory.ProgramOffset(address);

    internal ReadOnlyMemory<byte> TransitionTable(ushort address)
    {
        ReadOnlyMemory<byte> source = data ?? original;
        return source.Slice(ProgramOffset(address), 256);
    }

    public bool TakeNmi() => picture.TakeNmi();

    public bool TakeDma(out byte page)
    {
        page = dmaPage.GetValueOrDefault();
        if (!dmaPage.HasValue)
        {
            return false;
        }
        dmaPage = null;
        return true;
    }

    public byte Peek(ushort address) => address switch
    {
        < 0x2000 => memory.Peek(address),
        >= 0x8000 when memory.Mapper is Mmc5 banks && banks.HighRamOffset(address) is int offset => ProgramRam[offset],
        _ when IsProgramRom(address) => memory.Peek(address),
        >= 0x8000 when memory.Mapper is not null => memory.Mapper.ReadHigh(address, openBus),
        >= 0x4020 when memory.Mapper?.ReadLow(address, openBus) is byte register => register,
        >= 0x6000 when memory.Mapper is Mmc3 { InternalRam: true } internalRam =>
            internalRam.ReadInternal(address, ProgramRam, openBus),
        >= 0x6000 when ProgramRam.Length == 0 || memory.Mapper?.RamEnabled == false => openBus,
        >= 0x6000 => ProgramRam[(RamBase + address - 0x6000) % ProgramRam.Length],
        _ => throw new NotSupportedException($"No side-effect-free view at ${address:X4}.")
    };

    public void DefineTable(int offset, ReadOnlySpan<byte> values)
    {
        if (!values.SequenceEqual(original.Span.Slice(offset, values.Length)))
        {
            data ??= original.ToArray();
        }
        if (data is not null)
        {
            values.CopyTo(data.AsSpan(offset));
        }
    }

    internal byte ReadData(ushort address)
    {
        Read(address);
        if (data is not null && IsProgramRom(address))
        {
            openBus = data[ProgramOffset(address)];
        }
        return openBus;
    }

    internal byte ReadDuringSampleHalt(ushort address)
    {
        if (address is Ports.ControllerOne or Ports.ControllerTwo)
        {
            Clock();
            return openBus;
        }
        return Read(address);
    }

    public byte Read(ushort address)
    {
        Clock();
        if (address is 0xFFFA or 0xFFFB && memory.Mapper is Mmc5 banks)
        {
            banks.ReadNmiVector();
        }
        if (address >= 0x8000)
        {
            memory.Mapper?.BeforeProgramRead(address);
        }
        openBus = address switch
        {
            < 0x2000 or >= 0x6000 => Peek(address),
            < 0x4000 => picture.ReadRegister(address & 7, Frame != startupFrame),
            0x4015 => audio.ReadStatus(),
            0x4016 => ReadPad(PlayerOne, ref firstShift),
            0x4017 => (byte)(ReadPad(PlayerTwo, ref secondShift) | Keys.Read(keyboardRow, keyboardUpper)),
            >= 0x4020 when IsProgramRom(address) => memory.Peek(address),
            >= 0x4020 when memory.Mapper?.ReadLow(address, openBus) is byte register => register,
            _ => openBus
        };
        if (address >= 0x8000)
        {
            memory.Mapper?.ProgramRead(address, openBus);
        }
        else if (address is >= 0x4020 and < 0x6000 && memory.Mapper is TxcBoard chip)
        {
            chip.RegisterRead(address);
        }
        return openBus;
    }

    public void Write(ushort address, byte value)
    {
        byte? maskWrite = (address & 0xE007) switch
        {
            0x2001 => value,
            _ => null
        };
        Clock(maskWrite);
        openBus = value;
        switch (address)
        {
            case < 0x2000:
                memory.Write(address, value, Cycles);
                break;
            case >= 0x2010 and <= 0x201F when memory.Mapper is OneBus chip:
                chip.WriteVideo(address, value);
                break;
            case < 0x4000:
                picture.WriteRegister(address & 7, value);
                break;
            case 0x4014:
                dmaPage = value;
                break;
            case 0x4016:
                if (strobe && (value & 1) == 0)
                {
                    keyboardRow = 0;
                    firstShift = PlayerOne;
                    secondShift = PlayerTwo;
                }
                else if ((value & 7) == 4 && keyboardUpper)
                {
                    keyboardRow = (keyboardRow + 1) % 13;
                }
                keyboardUpper = (value & 2) != 0;
                strobe = (value & 1) != 0;
                break;
            case <= 0x4017:
                audio.Write(address, value);
                break;
            case >= 0x5000 and < 0x6000 when memory.Mapper is Mmc3 { Scrambled: true } scrambled:
                scrambled.Write(address, value, Cycles);
                break;
            case >= 0x4020 and < 0x8000 when memory.Mapper?.WriteLow(address, value) == true:
                break;
            case >= 0x4018 and < 0x6000:
            case >= 0x8000 when memory.MapperNumber == 0:
                UnmappedWrite?.Invoke(new BusAccess(Cycles, BusAccessKind.Write, address, value));
                break;
            case >= 0x6000 and < 0x8000 when memory.Mapper is Mmc3 { InternalRam: true } internalRam:
                internalRam.WriteInternal(address, ProgramRam, value);
                break;
            case >= 0x6000 and < 0x8000:
                if (ProgramRam.Length > 0 && memory.Mapper?.RamWritable != false)
                {
                    ProgramRam[(RamBase + address - 0x6000) % ProgramRam.Length] = value;
                }
                break;
            case >= 0x8000 when memory.Mapper is Mmc5 banks && banks.HighRamOffset(address) is int offset:
                if (banks.RamWritable)
                {
                    ProgramRam[offset] = value;
                }
                break;
            case >= 0x8000 when memory.Mapper is not null:
                memory.Write(address, value, Cycles);
                break;
            default:
                throw new NotSupportedException($"Unsupported Dendy bus write at ${address:X4}.");
        }
    }

    private byte ReadPad(byte buttons, ref byte shift)
    {
        if (strobe)
        {
            shift = buttons;
        }
        var value = (byte)((openBus & 0xE0) | (shift & 1));
        shift = (byte)((shift >> 1) | 0x80);
        return value;
    }

    private void Clock(byte? maskWrite = null)
    {
        if (Cycles == resetBoundary)
        {
            throw new ResetBoundaryReached();
        }
        Cycles++;
        audio.Clock();
        picture.ClockLatch();
        var frameComplete = Cycles == nextFrame;
        if (Frame != startupFrame)
        {
            var atVblank = picture.Clock(maskWrite);
            if (ntsc)
            {
                frameComplete = atVblank;
            }
        }
        if (frameComplete)
        {
            if (resetBoundary >= 0)
            {
                resetBoundary = Cycles;
            }
            LastFrameCycle = Cycles;
            Frame++;
            nextFrame = Cycles + CyclesPerFrame;
        }
    }

    internal bool HasInstructionHooks => instructions.Count != 0 || observers.Count != 0;

    public void RunFrame(IRecompiledProgram program)
    {
        var start = Frame;
        if (start == 0 && Cpu.Cycles == 0 && program.InitialFrameCounter is byte mode)
        {
            audio.Write(Ports.AudioFrameCounter, mode);
        }
        audio.BeginFrame();
        if (resetPending)
        {
            resetPending = false;
            startupFrame = Frame;
            nextFrame = Cycles + FirstFrameCycles;
            dmaPage = null;
            resetDotPhase--;
            if (resetDotPhase == -2)
            {
                resetDotPhase += 3;
                nextFrame++;
            }
            picture.SoftReset(resetDotPhase);
            audio.SoftReset();
            memory.Mapper?.SoftReset();
            Cpu.SoftReset();
        }
        StartFrame();
        if (ResetPressed)
        {
            resetBoundary = nextFrame;
            ResetPressed = false;
        }
        Cpu.FrameProgram = program;
        Cpu.RunningFrame = start;
        try
        {
            while (Frame == start)
            {
                if (HasInstructionHooks)
                {
                    RunWithHooks(program);
                }
                else
                {
                    program.Step(Cpu);
                }
            }
        }
        catch (ResetBoundaryReached)
        {
        }
        finally
        {
            resetPending = Cycles == resetBoundary;
            resetBoundary = -1;
            Cpu.FrameProgram = null;
        }
    }
}
