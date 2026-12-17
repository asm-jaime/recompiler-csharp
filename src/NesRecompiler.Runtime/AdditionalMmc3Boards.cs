namespace NesRecompiler.Runtime;

internal sealed class Mapper012(NromCartridge cartridge) : Mmc3(cartridge)
{
    private byte character;

    public override int CharacterOffset(int address)
    {
        var high = (character >> ((address >> 10) & 4)) & 1;
        return (base.CharacterOffset(address) | (high << 18)) & CharacterMask;
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address >= 0x6000)
        {
            return false;
        }
        character = value;
        return true;
    }
}

internal sealed class ScrambledMmc3(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int mode;
    private bool selected;

    private byte Translate(byte value)
    {
        ReadOnlySpan<byte> command = [0, 3, 1, 5, 6, 7, 2, 4];
        return (byte)((value & 0xC0) | command[value & 7]);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (Cartridge.MapperNumber == 114 && address >= 0x5000 ||
            Cartridge.MapperNumber == 123 && address is >= 0x5800 and < 0x6000)
        {
            if (Cartridge.MapperNumber == 114 || (address & 1) == 0)
            {
                mode = value;
            }
            return true;
        }
        return false;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if (Cartridge.MapperNumber == 114 && (mode & 128) != 0)
        {
            return ((mode & 15) << 1) | ((address >> 13) & 1);
        }
        if (Cartridge.MapperNumber == 123 && (mode & 64) != 0)
        {
            var page = (mode & 5) | ((mode >> 2) & 10);
            if ((mode & 2) != 0)
            {
                page = (page & ~1) | ((address >> 14) & 1);
            }
            return (page << 1) | ((address >> 13) & 1);
        }
        return bank;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Cartridge.MapperNumber == 123)
        {
            if ((address & 0xE001) == 0x8000)
            {
                value = Translate(value);
            }
            base.Write(address, value, cycle);
            return;
        }
        switch (address & 0xE001)
        {
            case 0x8001:
                base.Write(0xA000, value, cycle);
                break;
            case 0xA000:
                base.Write(0x8000, Translate(value), cycle);
                selected = true;
                break;
            case 0xA001 when Cartridge.MapperNumber == 114:
                base.Write(0xC000, value, cycle);
                break;
            case 0xC000 when selected || Cartridge.MapperNumber == 182:
                selected = false;
                base.Write(0x8001, value, cycle);
                break;
            case 0xC001:
                if (Cartridge.MapperNumber == 182)
                {
                    base.Write(0xC000, value, cycle);
                }
                base.Write(0xC001, value, cycle);
                break;
            case 0xE000 or 0xE001:
                base.Write(address, value, cycle);
                break;
        }
    }
}

internal sealed class Mapper134(NromCartridge cartridge) : Mmc3(cartridge)
{
    private byte group;
    protected override int OuterProgram(int bank, ushort address) => (bank & 31) | ((group & 2) << 4);
    protected override int OuterCharacter(int bank) => (bank & 255) | ((group & 32) << 3);
    public override void SoftReset() => group = 0;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address != 0x6001)
        {
            return false;
        }
        group = value;
        return true;
    }
}

internal sealed class Mapper189(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int program;
    protected override int OuterProgram(int bank, ushort address) => program | ((address >> 13) & 3);

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x4120)
        {
            return false;
        }
        program = ((value | (value >> 4)) & 7) << 2;
        return true;
    }
}

internal sealed class Mapper197(NromCartridge cartridge) : Mmc3(cartridge)
{
    public override int CharacterOffset(int address)
    {
        var pins = (address & 0x1000) | ((address >> 1) & 0x400);
        if (Cartridge.Submapper == 2)
        {
            pins |= address & 0x800;
        }
        return ((CharacterBank(pins) << 11) | (address & 2047)) & CharacterMask;
    }
}

internal sealed class Mapper198(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] work = new byte[4096];

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x5000 || address >= 0x6000 && Cartridge.BatteryBacked)
        {
            return false;
        }
        work[address & 4095] = value;
        return true;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x6000 when Cartridge.BatteryBacked => null,
        >= 0x5000 => work[address & 4095],
        _ => null
    };

    protected override int OuterProgram(int bank, ushort address)
    {
        if (address >= 0xC000)
        {
            return Cartridge.ProgramRom.Length / 8192 - 2 + ((address >> 13) & 1);
        }
        var selected = Registers[6 + ((address >> 13) & 1)];
        return selected switch
        {
            >= 64 => selected & 0x4F,
            _ => selected
        };
    }

    public override int CharacterOffset(int address)
    {
        if (Cartridge.CharacterRom.IsEmpty && !Registers[..6].ContainsAnyExcept((byte)0))
        {
            return address;
        }
        return base.CharacterOffset(address);
    }
}

internal sealed class Mapper199(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] extra = [254, 255, 1, 3];
    private int? screen;
    public override int? SingleScreen => screen;

    protected override int OuterProgram(int bank, ushort address) => address switch
    {
        >= 0xC000 => extra[(address >> 13) & 1],
        _ => bank
    };

    public override int CharacterOffset(int address)
    {
        var bank = (address >> 10) switch
        {
            0 => Registers[0],
            1 => extra[2],
            2 => Registers[1],
            3 => extra[3],
            _ => CharacterBank(address)
        };
        if (bank < 8)
        {
            return Cartridge.CharacterRom.Length + (bank << 10) + (address & 1023);
        }
        return ((bank << 10) | (address & 1023)) & CharacterMask;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE001)
        {
            case 0x8001 when (Selection & 8) != 0:
                extra[Selection & 3] = value;
                return;
            case 0xA000:
                screen = (value & 2) switch
                {
                    0 => null,
                    _ => value & 1
                };
                break;
        }
        base.Write(address, value, cycle);
    }
}

internal sealed class Mapper245(NromCartridge cartridge) : Mmc3(cartridge)
{
    protected override int OuterProgram(int bank, ushort address) => (bank & 63) | ((Registers[0] & 2) << 5);

    public override int CharacterOffset(int address)
    {
        if (Cartridge.CharacterRom.IsEmpty)
        {
            return address ^ ((Selection & 128) << 5);
        }
        return base.CharacterOffset(address);
    }
}

internal sealed class Mapper249(NromCartridge cartridge) : Mmc3(cartridge)
{
    private bool scramble;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address != 0x5000)
        {
            return false;
        }
        scramble = (value & 2) != 0;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if (!scramble)
        {
            return bank;
        }
        if (bank >= 32)
        {
            return Rearrange(bank - 32);
        }
        return (bank & 1) | ((bank >> 3) & 2) | ((bank >> 1) & 4) | ((bank << 2) & 24);
    }

    protected override int OuterCharacter(int bank) => scramble switch
    {
        true => Rearrange(bank),
        false => bank
    };

    private int Rearrange(int bank) => (bank & 3) | ((bank >> 1) & 4) | ((bank >> 4) & 8) |
        ((bank >> 2) & 16) | ((bank << 3) & 32) | ((bank << 2) & 192);
}

internal sealed class Mapper250(NromCartridge cartridge) : Mmc3(cartridge)
{
    public override void Write(ushort address, byte value, long cycle) =>
        base.Write((ushort)((address & 0xE000) | ((address >> 10) & 1)), (byte)address, cycle);
}

internal sealed class Mapper263(NromCartridge cartridge) : Mmc3(cartridge)
{
    public override void Write(ushort address, byte value, long cycle)
    {
        value = (byte)((value & 0xD8) | ((value & 32) >> 4) | ((value & 4) << 3) | ((value & 2) >> 1) | ((value & 1) << 2));
        address = address switch
        {
            0x9000 => 0x8001,
            0xD000 => 0xC001,
            0xF000 => 0xE001,
            _ => address
        };
        base.Write(address, value, cycle);
    }
}
