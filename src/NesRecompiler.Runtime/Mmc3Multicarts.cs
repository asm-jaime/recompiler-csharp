namespace NesRecompiler.Runtime;

internal sealed class Mapper045(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] registers = new byte[4];
    private int next;

    private bool Locked => (registers[3] & 0x40) != 0;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || Locked)
        {
            return false;
        }
        registers[next] = value;
        next = (next + 1) & 3;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address) =>
        (bank & ((registers[3] & 0x3F) ^ 0x3F)) | registers[1];

    protected override int OuterCharacter(int bank)
    {
        var mask = registers[2] switch
        {
            0 => 0xFF,
            _ => 0xFF >> (~registers[2] & 0x0F)
        };
        return (bank & mask) | registers[0] | ((registers[2] >> 4) << 8);
    }
}

internal sealed class Mapper052(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int outer;
    private bool locked;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || locked || !RamWritable)
        {
            return false;
        }
        outer = value;
        locked = (value & 0x80) != 0;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        var high = (outer & 7) << 4;
        return (outer & 8) switch
        {
            0 => (bank & 0x1F) | (high & 0x60),
            _ => (bank & 0x0F) | high
        };
    }

    protected override int OuterCharacter(int bank)
    {
        var high = ((outer & 0x30) << 3) | ((outer & 4) << 7);
        return (outer & 0x40) switch
        {
            0 => (bank & 0xFF) | (high & 0x300),
            _ => (bank & 0x7F) | high
        };
    }
}

internal sealed class Mapper205(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int block;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        block = value & 3;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address) => block switch
    {
        0 or 1 => (bank & 0x1F) | (block << 4),
        _ => (bank & 0x0F) | (block << 4)
    };

    protected override int OuterCharacter(int bank) => block switch
    {
        0 or 1 => (bank & 0xFF) | (block << 7),
        _ => (bank & 0x7F) | (block << 7)
    };
}

internal sealed class Mapper115(NromCartridge cartridge) : Mmc3(cartridge)
{
    private bool whole;
    private int page;
    private int characterHigh;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        if ((address & 1) == 0)
        {
            whole = (value & 0x80) != 0;
            page = (value & 0x0F) >> 1;
        }
        else
        {
            characterHigh = (value & 1) << 8;
        }
        return false;
    }

    protected override int OuterProgram(int bank, ushort address) => whole switch
    {
        true => page * 4 + ((address >> 13) & 3),
        false => bank
    };

    protected override int OuterCharacter(int bank) => bank | characterHigh;
}

internal sealed class Mapper044(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int block;

    public override void Write(ushort address, byte value, long cycle)
    {
        base.Write(address, value, cycle);
        if ((address & 0xE001) == 0xA001)
        {
            block = value & 7;
        }
    }

    protected override int OuterProgram(int bank, ushort address) => block switch
    {
        6 or 7 => (bank & 0x1F) | 0x60,
        _ => (bank & 0x0F) | (block << 4)
    };

    protected override int OuterCharacter(int bank) => block switch
    {
        6 or 7 => (bank & 0xFF) | 0x300,
        _ => (bank & 0x7F) | (block << 7)
    };
}

internal sealed class Mapper047(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int block;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !RamWritable)
        {
            return false;
        }
        block = value & 1;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address) => (bank & 0x0F) | (block << 4);

    protected override int OuterCharacter(int bank) => (bank & 0x7F) | (block << 7);
}

internal sealed class Mapper049(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int block;
    private int page;
    private bool inner;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !RamWritable)
        {
            return false;
        }
        inner = (value & 1) != 0;
        page = (value >> 4) & 3;
        block = (value >> 6) & 3;
        return false;
    }

    protected override int OuterProgram(int bank, ushort address) => inner switch
    {
        true => (bank & 0x0F) | (block << 4),
        false => page * 4 + ((address >> 13) & 3)
    };

    protected override int OuterCharacter(int bank) => (bank & 0x7F) | (block << 7);
}

internal sealed class Mapper037(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int outer;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !RamWritable)
        {
            return false;
        }
        outer = value & 7;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        var middle = (outer & 3) switch
        {
            3 => 8,
            _ => 0
        };
        return ((outer << 2) & 0x10) | middle | (bank & ((outer << 1) | 7));
    }

    protected override int OuterCharacter(int bank) => bank | ((outer << 5) & 0x80);
}

internal sealed class Fk23c : Mmc3
{
    private readonly byte[] registers = [0, 2, 4, 5, 6, 7, 0, 1, 0xFE, 0xFF, 0xFF, 0xFF];
    private int programMode;
    private int outerCharacterSize;
    private bool mmc3Characters = true;
    private bool cnromCharacters;
    private int programBase;
    private int characterBase;
    private bool extended;
    private bool singleScreenAllowed;
    private bool registersEnabled;
    private bool ramConfiguration;
    private bool invertProgram;
    private bool invertCharacter;
    private int current;
    private int mirroring;
    private int cnromRegister;

    public Fk23c(NromCartridge cartridge) : base(cartridge)
    {
        if (cartridge.ProgramRom.Length == 1024 * 1024 && cartridge.CharacterRom.Length == cartridge.ProgramRom.Length)
        {
            programBase = 0x20;
        }
    }

    public override bool Vertical => (mirroring & Allowed) == 0;
    internal override ReadOnlySpan<byte> BankRegisters => registers.AsSpan(0, 8);
    internal override byte BankSelection
    {
        get
        {
            var selection = current & 7;
            if (invertProgram)
            {
                selection |= 0x40;
            }
            if (invertCharacter)
            {
                selection |= 0x80;
            }
            return (byte)selection;
        }
    }

    public override int? SingleScreen => (mirroring & Allowed) switch
    {
        2 => 0,
        3 => 1,
        _ => null
    };

    private int Allowed => singleScreenAllowed switch
    {
        true => 3,
        false => 1
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or >= 0x6000)
        {
            return false;
        }
        if ((registersEnabled || !ramConfiguration) && (address & 0x5010) == 0x5010)
        {
            Configure(address & 3, value);
        }
        return true;
    }

    private void Configure(int register, byte value)
    {
        switch (register)
        {
            case 0:
                programMode = value & 7;
                outerCharacterSize = (value >> 4) & 1;
                mmc3Characters = (value & 0x40) == 0;
                programBase = (programBase & ~0x180) | ((value & 0x80) << 1) | ((value & 8) << 4);
                break;
            case 1:
                programBase = (programBase & ~0x7F) | (value & 0x7F);
                break;
            case 2:
                programBase = (programBase & ~0x200) | ((value & 0x40) << 3);
                characterBase = value;
                cnromRegister = 0;
                break;
            default:
                extended = (value & 2) != 0;
                cnromCharacters = (value & 0x44) != 0;
                break;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (cnromCharacters && (address <= 0x9FFF || address >= 0xC000))
        {
            cnromRegister = value & 3;
        }
        switch (address & 0xE001)
        {
            case 0x8000:
                invertProgram = (value & 0x40) != 0;
                invertCharacter = (value & 0x80) != 0;
                current = value & 0x0F;
                break;
            case 0x8001:
                var index = current & (extended switch
                {
                    true => 0x0F,
                    false => 0x07
                });
                if (index < 12)
                {
                    registers[index] = value;
                }
                break;
            case 0xA000:
                mirroring = value & 3;
                break;
            case 0xA001:
                if ((value & 0x20) == 0)
                {
                    value &= 0xC0;
                }
                singleScreenAllowed = (value & 8) != 0;
                ramConfiguration = (value & 0x20) != 0;
                registersEnabled = (value & 0x40) != 0;
                base.Write(address, value, cycle);
                break;
            default:
                base.Write(address, value, cycle);
                break;
        }
    }

    public override int ProgramOffset(ushort address)
    {
        var slot = (address >> 13) & 3;
        var bank = programMode switch
        {
            < 3 => InnerProgram(slot),
            3 => (programBase << 1) | (slot & 1),
            _ => ((programBase & 0xFFE) << 1) | slot
        };
        var count = Math.Max(1, Cartridge.ProgramRom.Length / 8192);
        return (bank % count) * 8192 + (address & 0x1FFF);
    }

    private int InnerProgram(int slot)
    {
        if (invertProgram && (slot & 1) == 0)
        {
            slot ^= 2;
        }
        if (extended)
        {
            return registers[slot + 6] | (programBase << 1);
        }
        var mask = 0x3F >> programMode;
        var outer = (programBase << 1) & ~mask;
        var inner = slot switch
        {
            0 => registers[6],
            1 => registers[7],
            2 => 0xFE,
            _ => 0xFF
        };
        return (inner & mask) | outer;
    }

    public override int CharacterOffset(int address)
    {
        var slot = (address >> 10) & 7;
        var page = mmc3Characters switch
        {
            false => CnromPage(slot),
            true => Mmc3Page(slot)
        };
        var count = Math.Max(8192, Cartridge.CharacterRom.Length) / 1024;
        return (page % count) * 1024 + (address & 0x3FF);
    }

    private int CnromPage(int slot)
    {
        var mask = (cnromCharacters, outerCharacterSize) switch
        {
            (false, _) => 0,
            (true, 0) => 3,
            _ => 1
        };
        return (((cnromRegister & mask) | characterBase) << 3) + slot;
    }

    private int Mmc3Page(int slot)
    {
        if (invertCharacter)
        {
            slot ^= 4;
        }
        if (extended)
        {
            int[] order = [0, 10, 1, 11, 2, 3, 4, 5];
            return registers[order[slot]] | (characterBase << 3);
        }
        var mask = outerCharacterSize switch
        {
            0 => 0xFF,
            _ => 0x7F
        };
        var outer = (characterBase << 3) & ~mask;
        var inner = slot switch
        {
            0 => registers[0] & 0xFE,
            1 => registers[0] | 1,
            2 => registers[1] & 0xFE,
            3 => registers[1] | 1,
            _ => registers[slot - 2]
        };
        return (inner & mask) | outer;
    }
}
