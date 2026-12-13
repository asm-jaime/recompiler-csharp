namespace NesRecompiler.Runtime;

public interface IRecompiledProgram
{
    void Step(RecompiledMachine machine);
}

public enum BusAccessKind
{
    Read,
    Write
}

public readonly record struct BusAccess(long Cycle, BusAccessKind Kind, ushort Address, byte Value);

public sealed class RecompiledMachine(NromCartridge cartridge)
{
    private readonly byte[] zeroPage = new byte[256];

    public ushort ProgramCounter { get; private set; } = cartridge.ResetVector;
    public long Cycles { get; private set; }
    public byte Accumulator { get; private set; }
    public bool Negative { get; private set; }
    public bool Zero { get; private set; }
    public event Action<BusAccess>? BusAccessed;

    public byte PeekZeroPage(byte address) => zeroPage[address];

    public void LoadAccumulatorImmediate(byte value)
    {
        FetchInstruction(2);
        Accumulator = value;
        Negative = (value & 0x80) != 0;
        Zero = value == 0;
    }

    public void StoreAccumulatorZeroPage(byte address)
    {
        FetchInstruction(2);
        zeroPage[address] = Accumulator;
        Record(BusAccessKind.Write, address, Accumulator);
    }

    public void JumpAbsolute(ushort target)
    {
        FetchInstruction(3);
        ProgramCounter = target;
    }

    private void FetchInstruction(int size)
    {
        for (var index = 0; index < size; index++)
        {
            var address = ProgramCounter;
            var value = cartridge.Read(address);
            ProgramCounter++;
            Record(BusAccessKind.Read, address, value);
        }
    }

    private void Record(BusAccessKind kind, ushort address, byte value)
    {
        Cycles++;
        BusAccessed?.Invoke(new BusAccess(Cycles, kind, address, value));
    }
}
