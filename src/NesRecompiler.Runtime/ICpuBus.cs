namespace NesRecompiler.Runtime;

public interface ICpuBus
{
    string ImageSha256 { get; }
    bool IsProgramRom(ushort address) => address >= 0x8000;
    int ProgramOffset(ushort address);
    byte Read(ushort address);
    void Write(ushort address, byte value);
    byte Peek(ushort address);
    bool IrqAsserted { get; }
}

public interface IConsoleBus : ICpuBus
{
    bool TakeNmi();
    bool TakeDma(out byte page);
    long Cycles { get; }
}

public readonly record struct CpuState(ushort ProgramCounter, byte StackPointer, byte Accumulator, byte X, byte Y, byte Status);
