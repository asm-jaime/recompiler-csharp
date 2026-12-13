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
            case 0x10:
                {
                    var offset = (sbyte)read(ProgramCounter++);
                    if ((Status & 0x80) != 0)
                    {
                        break;
                    }
                    read(ProgramCounter);
                    var low = (byte)ProgramCounter + offset;
                    if (low is < 0 or > 255)
                    {
                        read((ushort)((ProgramCounter & 0xFF00) + (byte)low));
                    }
                    ProgramCounter = (ushort)(ProgramCounter + offset);
                    break;
                }
            case 0x20:
                {
                    var low = read(ProgramCounter++);
                    read((ushort)(0x100 + StackPointer));
                    write((ushort)(0x100 + StackPointer--), (byte)(ProgramCounter >> 8));
                    write((ushort)(0x100 + StackPointer--), (byte)ProgramCounter);
                    var high = read(ProgramCounter);
                    ProgramCounter = (ushort)((high << 8) | low);
                    break;
                }
            case 0x60:
                {
                    read(ProgramCounter);
                    read((ushort)(0x100 + StackPointer));
                    var low = read((ushort)(0x100 + ++StackPointer));
                    var high = read((ushort)(0x100 + ++StackPointer));
                    ProgramCounter = (ushort)((high << 8) | low);
                    read(ProgramCounter++);
                    break;
                }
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
            case 0x9A:
                read(ProgramCounter);
                StackPointer = X;
                break;
            case 0xA2:
                X = read(ProgramCounter++);
                UpdateNegativeAndZero(X);
                break;
            case 0xAD:
                {
                    var low = read(ProgramCounter++);
                    var high = read(ProgramCounter++);
                    Accumulator = read((ushort)((high << 8) | low));
                    UpdateNegativeAndZero(Accumulator);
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

    private void UpdateNegativeAndZero(byte value)
    {
        Status &= 0x7D;
        if (value == 0)
        {
            Status |= 0x02;
        }
        else if (value >= 128)
        {
            Status |= 0x80;
        }
    }
}
