namespace NesRecompiler.Reference;

public sealed partial class ReferenceCpu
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
        if (opcode is
            0x02 or 0x03 or 0x04 or 0x07 or 0x0B or 0x0C or 0x0F or
            0x12 or 0x13 or 0x14 or 0x17 or 0x1A or 0x1B or 0x1C or 0x1F or
            0x22 or 0x23 or 0x27 or 0x2B or 0x2F or
            0x32 or 0x33 or 0x34 or 0x37 or 0x3A or 0x3B or 0x3C or 0x3F or
            0x42 or 0x43 or 0x44 or 0x47 or 0x4B or 0x4F or
            0x52 or 0x53 or 0x54 or 0x57 or 0x5A or 0x5B or 0x5C or 0x5F or
            0x62 or 0x63 or 0x64 or 0x67 or 0x6B or 0x6F or
            0x72 or 0x73 or 0x74 or 0x77 or 0x7A or 0x7B or 0x7C or 0x7F or
            0x80 or 0x82 or 0x83 or 0x87 or 0x89 or 0x8B or 0x8F or
            0x92 or 0x93 or 0x97 or 0x9B or 0x9C or 0x9E or 0x9F or
            0xA3 or 0xA7 or 0xAB or 0xAF or
            0xB2 or 0xB3 or 0xB7 or 0xBB or 0xBF or
            0xC2 or 0xC3 or 0xC7 or 0xCB or 0xCF or
            0xD2 or 0xD3 or 0xD4 or 0xD7 or 0xDA or 0xDB or 0xDC or 0xDF or
            0xE2 or 0xE3 or 0xE7 or 0xEB or 0xEF or
            0xF2 or 0xF3 or 0xF4 or 0xF7 or 0xFA or 0xFB or 0xFC or 0xFF)
        {
            throw new NotSupportedException($"Unsupported reference opcode ${opcode:X2}.");
        }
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
                Execute(opcode, read, write);
                break;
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
