namespace NesRecompiler.Reference;

public sealed partial class ReferenceCpu
{
    private void Execute(byte opcode, Func<ushort, byte> read, Action<ushort, byte> write)
    {
        byte Next() => read(ProgramCounter++);
        ushort Word() => (ushort)(Next() + 256 * Next());
        void Push(byte value) => write((ushort)(0x100 + StackPointer--), value);
        byte Pull() => read((ushort)(0x100 + ++StackPointer));
        byte Restore(byte value) => (byte)((value & 0xEF) | 0x20);
        var group = opcode >> 5;
        var mode = (opcode >> 2) & 7;

        if ((opcode & 0x1F) == 0x10)
        {
            var delta = (sbyte)Next();
            var mask = (opcode >> 6) switch
            {
                0 => 0x80,
                1 => 0x40,
                2 => 1,
                _ => 2
            };
            if (((Status & mask) != 0) == ((opcode & 0x20) != 0))
            {
                read(ProgramCounter);
                var target = (ushort)(ProgramCounter + delta);
                if ((target ^ ProgramCounter) >= 256)
                {
                    read((ushort)((ProgramCounter & 0xFF00) + (byte)target));
                }
                ProgramCounter = target;
            }
            return;
        }

        switch (opcode)
        {
            case 0x00:
                Next();
                Push((byte)(ProgramCounter >> 8));
                Push((byte)ProgramCounter);
                Push((byte)(Status | 0x30));
                Status |= 4;
                ProgramCounter = (ushort)(read(0xFFFE) + 256 * read(0xFFFF));
                return;
            case 0x08:
                read(ProgramCounter);
                Push((byte)(Status | 0x30));
                return;
            case 0x48:
                read(ProgramCounter);
                Push(Accumulator);
                return;
            case 0x28:
            case 0x40:
            case 0x68:
                read(ProgramCounter);
                read((ushort)(0x100 + StackPointer));
                if (opcode == 0x68)
                {
                    Accumulator = Pull();
                    UpdateNegativeAndZero(Accumulator);
                    return;
                }
                Status = Restore(Pull());
                if (opcode == 0x40)
                {
                    ProgramCounter = (ushort)(Pull() + 256 * Pull());
                }
                return;
            case 0x4C:
                ProgramCounter = Word();
                return;
            case 0x6C:
                var pointer = Word();
                var low = read(pointer);
                var high = read((ushort)((pointer & 0xFF00) + (byte)(pointer + 1)));
                ProgramCounter = (ushort)(low + high * 256);
                return;
        }

        if ((opcode & 0x0F) is 8 or 10)
        {
            read(ProgramCounter);
            switch (opcode)
            {
                case 0x18:
                    Status &= 0xFE;
                    return;
                case 0x38:
                    Status |= 1;
                    return;
                case 0x58:
                    Status &= 0xFB;
                    return;
                case 0xB8:
                    Status &= 0xBF;
                    return;
                case 0xF8:
                    Status |= 8;
                    return;
                case 0xEA:
                    return;
                case 0x88:
                    UpdateNegativeAndZero(--Y);
                    return;
                case 0xC8:
                    UpdateNegativeAndZero(++Y);
                    return;
                case 0xCA:
                    UpdateNegativeAndZero(--X);
                    return;
                case 0xE8:
                    UpdateNegativeAndZero(++X);
                    return;
                case 0x8A:
                    Accumulator = X;
                    UpdateNegativeAndZero(Accumulator);
                    return;
                case 0x98:
                    Accumulator = Y;
                    UpdateNegativeAndZero(Accumulator);
                    return;
                case 0xAA:
                    X = Accumulator;
                    UpdateNegativeAndZero(X);
                    return;
                case 0xA8:
                    Y = Accumulator;
                    UpdateNegativeAndZero(Y);
                    return;
                case 0xBA:
                    X = StackPointer;
                    UpdateNegativeAndZero(X);
                    return;
                case 0x0A or 0x2A or 0x4A or 0x6A:
                    Accumulator = Modify(group, Accumulator);
                    return;
                default:
                    throw new NotSupportedException($"Unsupported reference opcode ${opcode:X2}.");
            }
        }

        var store = group == 4;
        var modify = (opcode & 3) == 2 && group is not (4 or 5);
        ushort address;
        switch (mode)
        {
            case 0 when opcode is 0xA0 or 0xC0 or 0xE0:
            case 2:
                address = ProgramCounter++;
                break;
            case 0:
                var indirect = Next();
                read(indirect);
                indirect += X;
                address = (ushort)(read(indirect) + read((byte)(indirect + 1)) * 256);
                break;
            case 1:
                address = Next();
                break;
            case 3:
                address = Word();
                break;
            case 5:
                var zeroPage = Next();
                read(zeroPage);
                var index = X;
                if (opcode is 0x96 or 0xB6)
                {
                    index = Y;
                }
                address = (byte)(zeroPage + index);
                break;
            default:
                ushort basis;
                if (mode == 4)
                {
                    var slot = Next();
                    basis = (ushort)(read(slot) + read((byte)(slot + 1)) * 256);
                }
                else
                {
                    basis = Word();
                }
                var displacement = Y;
                if (mode == 7 && opcode != 0xBE)
                {
                    displacement = X;
                }
                address = (ushort)(basis + displacement);
                if (store || modify || (byte)basis + displacement > 255)
                {
                    read((ushort)((basis & 0xFF00) + (byte)address));
                }
                break;
        }

        if (store)
        {
            var stored = (opcode & 3) switch
            {
                0 => Y,
                1 => Accumulator,
                _ => X
            };
            write(address, stored);
            return;
        }
        var value = read(address);
        if (modify)
        {
            write(address, value);
            write(address, Modify(group, value));
            return;
        }
        if ((opcode & 3) == 1)
        {
            switch (group)
            {
                case 0:
                    Accumulator |= value;
                    break;
                case 1:
                    Accumulator &= value;
                    break;
                case 2:
                    Accumulator ^= value;
                    break;
                case 3 or 7:
                    var operand = (int)value;
                    if (group == 7)
                    {
                        operand = 255 - value;
                    }
                    var sum = Accumulator + operand + (Status & 1);
                    var signedSum = (sbyte)Accumulator + (sbyte)operand + (Status & 1);
                    Status &= 0xBE;
                    if (sum > 255)
                    {
                        Status |= 1;
                    }
                    if (signedSum is < -128 or > 127)
                    {
                        Status |= 0x40;
                    }
                    Accumulator = (byte)sum;
                    break;
                case 5:
                    Accumulator = value;
                    break;
                case 6:
                    Compare(Accumulator, value);
                    return;
            }
            UpdateNegativeAndZero(Accumulator);
            return;
        }
        switch (opcode)
        {
            case 0x24 or 0x2C:
                Status = (byte)((Status & 0x3D) | (value & 0xC0));
                if ((value & Accumulator) == 0)
                {
                    Status |= 2;
                }
                break;
            case 0xA0 or 0xA4 or 0xAC or 0xB4 or 0xBC:
                Y = value;
                UpdateNegativeAndZero(Y);
                break;
            case 0xA6 or 0xAE or 0xB6 or 0xBE:
                X = value;
                UpdateNegativeAndZero(X);
                break;
            case 0xC0 or 0xC4 or 0xCC:
                Compare(Y, value);
                break;
            case 0xE0 or 0xE4 or 0xEC:
                Compare(X, value);
                break;
            default:
                throw new NotSupportedException($"Unsupported reference opcode ${opcode:X2}.");
        }
    }

    private void Compare(byte left, byte right)
    {
        Status &= 0xFE;
        if (left >= right)
        {
            Status |= 1;
        }
        UpdateNegativeAndZero((byte)(left - right));
    }

    private byte Modify(int group, byte value)
    {
        var carry = Status & 1;
        if (group is 0 or 1)
        {
            Status = (byte)((Status & 0xFE) | (value >> 7));
        }
        if (group is 2 or 3)
        {
            Status = (byte)((Status & 0xFE) | (value & 1));
        }
        var result = group switch
        {
            0 => value * 2,
            1 => value * 2 + carry,
            2 => value / 2,
            3 => value / 2 + carry * 128,
            6 => value - 1,
            7 => value + 1,
            _ => throw new InvalidOperationException()
        };
        UpdateNegativeAndZero((byte)result);
        return (byte)result;
    }
}
