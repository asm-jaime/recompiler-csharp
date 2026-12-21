namespace NesRecompiler.Runtime;

public sealed record CellSite(string Target, Action<Func<int, int, MovementHeading, bool>> Bind);

public interface IRecompiledProgram
{
    void Step(RecompiledMachine machine);

    byte? InitialFrameCounter => null;
    HorizontalSite[] HorizontalSites => [];
    ActionSite[] ActionSites => [];
    CellSite[] CellSites => [];
    string[] AmountTargets => [];
    void BindAmounts(Func<string, uint, uint, uint> amount) { }
}

public enum BusAccessKind
{
    Read,
    Write
}

public readonly record struct BusAccess(long Cycle, BusAccessKind Kind, ushort Address, byte Value);

public sealed partial class RecompiledMachine(ICpuBus bus, CpuState initialState)
{
    private const byte InterruptDisable = 0x04;
    private const byte DecimalFlag = 0x08;
    private bool irqPending;
    private bool nmiPending;
    private long ramCallCycle = -1;
    private ushort ramCallAddress;
    private readonly IConsoleBus? console = bus as IConsoleBus;

    public RecompiledMachine(NromCartridge cartridge)
        : this(new NromBus(cartridge), new CpuState(cartridge.ResetVector, 0xFD, 0, 0, 0, 0x24))
    {
    }

    public CpuState State { get; private set; } = initialState;
    public ushort ProgramCounter => State.ProgramCounter;
    public bool ExecutingProgramRom => bus.IsProgramRom(ProgramCounter);
    public byte Accumulator => State.Accumulator;
    public bool Negative => (State.Status & 0x80) != 0;
    public bool Zero => (State.Status & 0x02) != 0;
    public long Cycles { get; private set; }
    public event Action<BusAccess>? BusAccessed;
    public event Action<ushort>? DataRead;
    internal event Action<ushort>? StackPulled;

    public int ProgramOffset(int displacement) => bus.ProgramOffset((ushort)(ProgramCounter + displacement));

    public void RequireMapping(int opcode, int operand = -1, int high = -1)
    {
        if (ProgramOffset(0) != opcode || (operand >= 0 && ProgramOffset(1) != operand) ||
            (high >= 0 && ProgramOffset(2) != high))
        {
            throw new InvalidOperationException($"Unexpected instruction mapping at CPU ${ProgramCounter:X4}.");
        }
    }

    public void RequireImage(string expected)
    {
        if (bus.ImageSha256 != expected)
        {
            throw new InvalidDataException($"Image SHA-256 mismatch, expected {expected}, loaded {bus.ImageSha256}.");
        }
    }

    public InvalidOperationException MissingInstruction()
    {
        if (!ExecutingProgramRom)
        {
            return new InvalidOperationException($"Execution outside PRG at CPU ${ProgramCounter:X4}.");
        }
        var opcode = bus.Peek(ProgramCounter);
        if (opcode is 0x02 or 0x12 or 0x22 or 0x32 or 0x42 or 0x52 or 0x62 or 0x72 or 0x92 or 0xB2 or 0xD2 or 0xF2)
        {
            return new InvalidOperationException($"CPU halted on JAM ${opcode:X2} at CPU ${ProgramCounter:X4}, PRG ${ProgramOffset(0):X4}.");
        }
        return new InvalidOperationException($"No compiled code at CPU ${ProgramCounter:X4}, PRG ${ProgramOffset(0):X4}.");
    }

    public byte PeekZeroPage(byte address) => bus.Peek(address);

    public void LoadAccumulatorImmediate(byte value, byte? replacement = null)
    {
        value = Immediate(0xA9, value, replacement);
        State = State with { Accumulator = value, Status = LoadStatus(value) };
    }

    public void LoadXImmediate(byte value, byte? replacement = null)
    {
        value = Immediate(0xA2, value, replacement);
        State = State with { X = value, Status = LoadStatus(value) };
    }

    public void LoadAccumulatorAbsolute(ushort address)
    {
        Fetch(0xAD);
        Fetch((byte)address);
        Fetch((byte)(address >> 8));
        PollIrq();
        var value = ReadData(address);
        State = State with { Accumulator = value, Status = LoadStatus(value) };
    }

    private byte LoadStatus(byte value)
    {
        var status = (State.Status & ~0x82) | (value & 0x80);
        if (value == 0)
        {
            status |= 0x02;
        }
        return (byte)status;
    }

    public void StoreAccumulatorZeroPage(byte address)
    {
        Fetch(0x85);
        Fetch(address);
        PollIrq();
        Write(address, Accumulator);
    }

    public void StoreAccumulatorAbsolute(ushort address)
    {
        Fetch(0x8D);
        Fetch((byte)address);
        Fetch((byte)(address >> 8));
        PollIrq();
        Write(address, Accumulator);
    }

    public void ClearDecimal()
    {
        Fetch(0xD8);
        PollIrq();
        Read(ProgramCounter);
        State = State with { Status = (byte)(State.Status & ~DecimalFlag) };
    }

    public void SetInterruptDisable()
    {
        Fetch(0x78);
        PollIrq();
        Read(ProgramCounter);
        State = State with { Status = (byte)(State.Status | InterruptDisable) };
    }

    public void TransferXToStackPointer()
    {
        Fetch(0x9A);
        PollIrq();
        Read(ProgramCounter);
        State = State with { StackPointer = State.X };
    }

    private void Branch(byte opcode, byte displacement, bool taken)
    {
        Fetch(opcode);
        PollIrq();
        Fetch(displacement);
        if (!taken)
        {
            return;
        }

        var origin = ProgramCounter;
        var target = (ushort)(origin + (sbyte)displacement);
        Read(origin);
        if ((origin >> 8) != (target >> 8))
        {
            PollIrq();
            Read((ushort)((origin & 0xFF00) | (target & 0xFF)));
        }
        State = State with { ProgramCounter = target };
    }

    public void JumpAbsolute(ushort target)
    {
        Fetch(0x4C);
        Fetch((byte)target);
        PollIrq();
        Fetch((byte)(target >> 8));
        State = State with { ProgramCounter = target };
    }

    public bool MatchesCalledReturn()
    {
        if (Cycles != ramCallCycle || ProgramCounter >= 0x2000 || bus.Peek(ProgramCounter) != 0x60)
        {
            return false;
        }
        var low = bus.Peek((ushort)(0x100 | (byte)(State.StackPointer + 1)));
        var high = bus.Peek((ushort)(0x100 | (byte)(State.StackPointer + 2)));
        return (low | high << 8) == ramCallAddress;
    }

    public void JumpToSubroutine(ushort target)
    {
        Fetch(0x20);
        Fetch((byte)target);
        Read((ushort)(0x0100 | State.StackPointer));
        Push((byte)(ProgramCounter >> 8));
        Push((byte)ProgramCounter);
        PollIrq();
        Fetch((byte)(target >> 8));
        if (target < 0x2000 && ProgramCounter >= 0x8003 && ProgramOffset(0) >= 0)
        {
            ramCallCycle = Cycles;
            ramCallAddress = (ushort)(ProgramCounter - 1);
        }
        State = State with { ProgramCounter = target };
    }

    public void ReturnFromSubroutine()
    {
        Fetch(0x60);
        Read(ProgramCounter);
        Read((ushort)(0x0100 | State.StackPointer));
        var low = Pull();
        var high = Pull();
        PollIrq();
        var address = (ushort)(low | (high << 8));
        Read(address);
        State = State with { ProgramCounter = (ushort)(address + 1) };
    }

    public bool TryEnterInterrupt()
    {
        if (!nmiPending)
        {
            return TryEnterIrq();
        }
        nmiPending = false;
        irqPending = false;
        EnterInterrupt(0xFFFA);
        return true;
    }

    public bool TryEnterIrq()
    {
        if (!irqPending)
        {
            return false;
        }

        irqPending = false;
        EnterInterrupt(0xFFFE);
        return true;
    }

    internal void SoftReset()
    {
        nmiPending = false;
        irqPending = false;
        ramCallCycle = -1;
        ReadBus(ProgramCounter);
        ReadBus(ProgramCounter);
        for (var index = 0; index < 3; index++)
        {
            ReadBus((ushort)(0x100 | State.StackPointer));
            State = State with { StackPointer = unchecked((byte)(State.StackPointer - 1)) };
        }
        var low = ReadBus(0xFFFC);
        var high = ReadBus(0xFFFD);
        State = State with
        {
            ProgramCounter = (ushort)(low | (high << 8)),
            Status = (byte)(State.Status | InterruptDisable)
        };
    }

    private void EnterInterrupt(ushort vector)
    {
        Read(ProgramCounter);
        Read(ProgramCounter);
        Push((byte)(ProgramCounter >> 8));
        Push((byte)ProgramCounter);
        Push((byte)((State.Status & ~0x10) | 0x20));
        State = State with { Status = (byte)(State.Status | InterruptDisable) };
        var low = Read(vector);
        var high = Read((ushort)(vector + 1));
        State = State with { ProgramCounter = (ushort)(low | (high << 8)) };
    }

    private void PollIrq()
    {
        nmiPending |= console?.TakeNmi() == true;
        irqPending |= bus.IrqAsserted && (State.Status & InterruptDisable) == 0;
    }

    private void Push(byte value)
    {
        Write((ushort)(0x0100 | State.StackPointer), value);
        State = State with { StackPointer = (byte)(State.StackPointer - 1) };
    }

    private byte Pull()
    {
        State = State with { StackPointer = (byte)(State.StackPointer + 1) };
        var address = (ushort)(0x0100 | State.StackPointer);
        StackPulled?.Invoke(address);
        return Read(address);
    }

    private void Fetch(byte expected)
    {
        var address = ProgramCounter;
        var value = Read(address);
        if (value != expected)
        {
            throw new InvalidDataException(
                $"Code mismatch at CPU ${address:X4}, PRG ${bus.ProgramOffset(address):X4}, " +
                $"cycle {Cycles}, expected ${expected:X2}, fetched ${value:X2}.");
        }
        State = State with { ProgramCounter = (ushort)(address + 1) };
    }

    private byte ReadData(ushort address)
    {
        DataRead?.Invoke(address);
        return Read(address, true);
    }

    private void FetchSample(DendyConsole system)
    {
        var address = system.Delta.Address;
        DataRead?.Invoke(address);
        var sample = system.ReadData(address);
        system.Delta.Accept(sample);
        Record(BusAccessKind.Read, address, sample);
    }

    private byte Read(ushort address, bool data = false)
    {
        if (console is DendyConsole halted && halted.Delta.TakeCancelledHalt())
        {
            Record(BusAccessKind.Read, address, halted.ReadDuringSampleHalt(address));
        }
        if (console != null && console.TakeDma(out var page))
        {
            ReadBus(address);
            if ((console.Cycles & 1) != 0)
            {
                ReadBus(address);
            }
            for (var index = 0; index < 256; index++)
            {
                if (console is DendyConsole { Delta.Ready: true } duringCopy)
                {
                    FetchSample(duringCopy);
                    ReadBus(address);
                }
                Write(0x2004, ReadBus((ushort)((page << 8) | index)));
            }
        }
        if (console is DendyConsole { Delta.Ready: true } system)
        {
            var haltCycles = 2 + (int)(system.Cycles & 1);
            for (var cycle = 0; cycle < haltCycles; cycle++)
            {
                Record(BusAccessKind.Read, address, system.ReadDuringSampleHalt(address));
            }
            FetchSample(system);
        }
        if (data && bus is DendyConsole dendy)
        {
            var value = dendy.ReadData(address);
            Record(BusAccessKind.Read, address, value);
            return value;
        }
        return ReadBus(address);
    }

    private byte ReadBus(ushort address)
    {
        var value = bus.Read(address);
        Record(BusAccessKind.Read, address, value);
        return value;
    }

    private void Write(ushort address, byte value)
    {
        bus.Write(address, value);
        Record(BusAccessKind.Write, address, value);
    }

    private void Record(BusAccessKind kind, ushort address, byte value)
    {
        Cycles++;
        BusAccessed?.Invoke(new BusAccess(Cycles, kind, address, value));
    }
}
