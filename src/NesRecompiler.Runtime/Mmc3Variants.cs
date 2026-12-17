namespace NesRecompiler.Runtime;

internal sealed class TxSrom(NromCartridge cartridge) : Mmc3(cartridge)
{
    public override int? NamePage(int quadrant) => CharacterBank(quadrant << 10) >> 7;
    public override int CharacterOffset(int address) => base.CharacterOffset(address) & 0x1FFFF;
}

internal sealed class Mapper074(NromCartridge cartridge) : Mmc3(cartridge)
{
    public override int CharacterOffset(int address)
    {
        var bank = CharacterBank(address);
        var ram = Cartridge.MapperNumber switch
        {
            74 when bank is 8 or 9 => bank - 8,
            119 when bank is >= 64 and < 128 => bank & 7,
            191 when bank >= 128 => bank & 1,
            192 when bank is >= 8 and <= 11 => bank - 8,
            195 when bank < 4 => bank,
            _ => -1
        };
        if (ram >= 0)
        {
            return Cartridge.CharacterRom.Length + (ram << 10) + (address & 1023);
        }
        return (bank * 1024 + (address & 1023)) & CharacterMask;
    }
}

internal sealed class Mapper187(NromCartridge cartridge) : Mmc3(cartridge)
{
    private byte mode;
    private bool selected;

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5000 and < 0x6000 => 0x83,
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is 0x5000 or 0x6000)
        {
            mode = value;
        }
        return address is >= 0x5000 and < 0x7000;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address == 0x8000)
        {
            selected = true;
        }
        if (address != 0x8001 || selected)
        {
            base.Write(address, value, cycle);
        }
    }

    protected override int OuterProgram(int bank, ushort address) => (mode & 0xE0) switch
    {
        < 0x80 => bank & 63,
        0xE0 => (mode & 0x1C) | ((address >> 13) & 3),
        0xA0 => ((mode & 0x1E) << 1) | ((address >> 13) & 3),
        _ => ((mode & 0x1F) << 1) | ((address >> 13) & 1)
    };

    public override int CharacterOffset(int address)
    {
        var offset = base.CharacterOffset(address);
        if (CharacterPage(address) < 4)
        {
            offset |= 0x40000 & CharacterMask;
        }
        return offset;
    }
}

internal sealed class Mapper215(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int mode;
    private int block = 3;
    private int wiring;

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case 0x5000:
                mode = value;
                break;
            case 0x5001:
                block = value;
                break;
            case 0x5007:
                wiring = value & 7;
                break;
            default:
                return false;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        ReadOnlySpan<byte> ports = wiring switch
        {
            1 => [3, 2, 0, 4, 1, 5, 6, 7],
            3 => [5, 0, 1, 2, 3, 7, 6, 4],
            4 => [3, 1, 0, 5, 2, 4, 6, 7],
            _ => [0, 1, 2, 3, 4, 5, 6, 7]
        };
        var port = ports[((address >> 12) & 6) | (address & 1)];
        if (port == 0)
        {
            ReadOnlySpan<byte> registers = wiring switch
            {
                1 => [0, 2, 6, 1, 7, 3, 4, 5],
                2 => [0, 5, 4, 1, 7, 2, 6, 3],
                3 => [0, 6, 3, 7, 5, 2, 4, 1],
                4 => [0, 2, 5, 3, 6, 1, 7, 4],
                _ => [0, 1, 2, 3, 4, 5, 6, 7]
            };
            value = (byte)((value & 0xC0) | registers[value & 7]);
        }
        base.Write((ushort)(0x8000 | ((port & 6) << 12) | (port & 1)), value, cycle);
    }

    protected override int OuterCharacter(int bank)
    {
        if ((mode & 0x40) != 0)
        {
            bank = (bank & 0x7F) | ((block & 0x20) << 2);
        }
        return ((block & 12) << 6) | bank;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if ((mode & 0x80) != 0)
        {
            bank = (mode & 15) << 1;
        }
        if ((mode & 0x40) != 0)
        {
            bank = (bank & 15) | (block & 16);
        }
        bank = ((block & 3) << 5) | (bank & 31);
        return (mode & 0xA0) switch
        {
            0x80 => bank + ((address >> 13) & 1),
            0xA0 => bank + ((address >> 13) & 3),
            _ => bank
        };
    }
}
