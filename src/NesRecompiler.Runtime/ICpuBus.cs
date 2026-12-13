namespace NesRecompiler.Runtime;

public interface ICpuBus
{
    string ImageSha256 { get; }
    int ProgramOffset(ushort address);
    byte Read(ushort address);
    void Write(ushort address, byte value);
    byte Peek(ushort address);
    bool IrqAsserted { get; }
}

public readonly record struct CpuState(ushort ProgramCounter, byte StackPointer, byte Accumulator, byte X, byte Y, byte Status);
