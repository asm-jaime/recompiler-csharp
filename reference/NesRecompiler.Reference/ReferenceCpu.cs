namespace NesRecompiler.Reference;

public sealed class ReferenceCpu
{
    public ushort ProgramCounter { get; set; }
    public byte StackPointer { get; set; }
    public byte Accumulator { get; set; }
    public byte X { get; set; }
    public byte Y { get; set; }
    public byte Status { get; set; }

    public void Step(Func<ushort, byte> read, Action<ushort, byte> write)
    {
        var opcode = read(ProgramCounter++);
        switch (opcode)
        {
            case 0x78:
                read(ProgramCounter);
                Status |= 1 << 2;
                break;
            case 0x8D:
                {
                    var low = read(ProgramCounter++);
                    var high = read(ProgramCounter++);
                    write((ushort)((high << 8) | low), Accumulator);
                    break;
                }
            case 0xD8:
                read(ProgramCounter);
                Status &= 0xF7;
                break;
            default:
                throw new NotSupportedException($"Unsupported reference opcode ${opcode:X2}.");
        }
    }
}
