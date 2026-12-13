namespace NesRecompiler.Reference;

public sealed class ReferenceCpu
{
    public ushort ProgramCounter { get; set; }
    public byte StackPointer { get; set; }
    public byte Accumulator { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte Status { get; set; }

    public void Step(Func<ushort, byte> read)
    {
        var opcode = read(ProgramCounter++);
        switch (opcode)
        {
            case 0x78:
                read(ProgramCounter);
                Status |= 1 << 2;
                break;
            default:
                throw new NotSupportedException($"Unsupported reference opcode ${opcode:X2}.");
        }
    }
}
