namespace Ps1Recompiler.Runtime.Processor;

public readonly record struct Instruction(uint Word)
{
    public int Operation => (int)(Word >> 26);

    public int Source => (int)(Word >> 21) & 31;

    public int Target => (int)(Word >> 16) & 31;

    public int Destination => (int)(Word >> 11) & 31;

    public int Shift => (int)(Word >> 6) & 31;

    public int Function => (int)Word & 63;

    public uint Immediate => Word & 0xFFFF;

    public uint SignedImmediate => (uint)(short)Word;

    public bool IsBranch => Operation switch
    {
        0 => Function is 8 or 9,
        >= 1 and <= 7 => true,
        _ => false
    };

    public bool IsLoad => Operation switch
    {
        >= 32 and <= 38 => true,
        16 => Source == 0,
        18 => Source is 0 or 2,
        _ => false
    };

    public bool IsGeometryCommand => (Word & 0xFE000000) == 0x4A000000;

    public uint BranchTarget(uint address)
    {
        return address + 4 + (SignedImmediate << 2);
    }

    public uint JumpTarget(uint address)
    {
        return address + 4 & 0xF0000000 | (Word & 0x3FFFFFF) << 2;
    }

    public bool Reads(int register)
    {
        if (register == 0)
        {
            return false;
        }

        return Operation switch
        {
            0 => Function switch
            {
                0 or 2 or 3 => Target == register,
                8 or 9 or 17 or 19 => Source == register,
                12 or 13 or 16 or 18 => false,
                _ => Source == register || Target == register
            },
            2 or 3 or 15 => false,
            1 or 6 or 7 => Source == register,
            4 or 5 => Source == register || Target == register,
            16 or 18 => Source is 4 or 6 && Target == register,
            40 or 41 or 43 => Source == register || Target == register,
            42 or 46 => Source == register || Target == register,
            _ => Source == register
        };
    }

    public bool Writes(int register)
    {
        return Operation switch
        {
            0 => Function is not (8 or 12 or 13 or 17 or 19 or >= 24 and <= 27) && Destination == register,
            3 => register == 31,
            >= 8 and <= 15 => Target == register,
            _ => IsLoad && Target == register
        };
    }
}
