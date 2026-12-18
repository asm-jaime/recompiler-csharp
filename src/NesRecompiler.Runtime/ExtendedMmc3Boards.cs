namespace NesRecompiler.Runtime;

internal sealed class Mapper014(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] characters = new byte[8];
    private readonly byte[] programs = new byte[2];
    private bool vertical = true;
    private int mode;
    private bool Vrc => (mode & 2) == 0;

    public override bool Vertical => Vrc switch
    {
        true => vertical,
        false => base.Vertical
    };

    protected override int OuterProgram(int bank, ushort address) => address switch
    {
        < 0xC000 when Vrc => programs[(address >> 13) & 1],
        >= 0xC000 when Vrc => Cartridge.ProgramRom.Length / 8192 - 2 + ((address >> 13) & 1),
        _ => bank
    };

    public override int CharacterOffset(int address)
    {
        if (Vrc)
        {
            return ((characters[address >> 10] << 10) | (address & 1023)) & CharacterMask;
        }
        var high = CharacterPage(address) switch
        {
            < 4 => (mode & 8) << 5,
            < 6 => (mode & 32) << 3,
            _ => (mode & 128) << 1
        };
        return (base.CharacterOffset(address) | (high << 10)) & CharacterMask;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address == 0xA131)
        {
            mode = value;
        }
        if (!Vrc)
        {
            base.Write(address, value, cycle);
            return;
        }
        switch (address & 0xF003)
        {
            case 0x8000 or 0xA000:
                programs[(address >> 13) & 1] = value;
                break;
            case 0x9000:
                vertical = (value & 1) == 0;
                break;
            case >= 0xB000 and < 0xF000:
                var slot = ((address >> 12) - 11) * 2 + ((address >> 1) & 1);
                var shift = (address & 1) * 4;
                characters[slot] = (byte)((characters[slot] & ~(15 << shift)) | ((value & 15) << shift));
                break;
        }
    }
}

internal sealed class Mapper121(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly int[] extra = new int[3];
    private int outer = 32;
    private byte protection;
    private int command;
    private int data;
    private bool latched;

    public override void SoftReset()
    {
        Array.Clear(extra);
        outer = 32;
        protection = 0;
        command = 0;
        data = 0;
        latched = false;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5000 and < 0x6000 => protection,
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or >= 0x6000)
        {
            return false;
        }
        ReadOnlySpan<byte> responses = [0x83, 0x83, 0x42, 0];
        protection = responses[value & 3];
        if ((address & 0x5180) == 0x5180)
        {
            outer = (value & 128) >> 2;
        }
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if (command != 0 && address >= 0xA000)
        {
            return outer | extra[7 - (address >> 13)];
        }
        return outer | (bank & 31);
    }

    public override int CharacterOffset(int address)
    {
        var high = (Cartridge.ProgramRom.Length == Cartridge.CharacterRom.Length) switch
        {
            true => outer << 13,
            false when CharacterPage(address) < 4 => 0x40000,
            _ => 0
        };
        return (base.CharacterOffset(address) | high) & CharacterMask;
    }

    private void UpdateProgram()
    {
        switch (command)
        {
            case 0x20 or 0x29 or 0x2B or 0x2C or 0x3C or 0x3F or 0x26:
                latched = command != 0x26;
                if (command != 0x2C || data != 0)
                {
                    extra[0] = data;
                }
                break;
            case 0x28 or 0x2A:
                latched = false;
                extra[(command - 0x26) >> 1] = data;
                break;
            case 0x2F:
                break;
            default:
                command = 0;
                break;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address < 0xA000)
        {
            switch (address & 3)
            {
                case 3:
                    command = value & 63;
                    UpdateProgram();
                    address = 0x8000;
                    break;
                case 1:
                    data = ReverseSix(value);
                    if (!latched)
                    {
                        UpdateProgram();
                    }
                    break;
            }
        }
        base.Write(address, value, cycle);
    }
}

internal sealed class Mapper126(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] group = new byte[4];

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        var index = address & 3;
        if (index is 1 or 2 || (group[3] & 128) == 0)
        {
            group[index] = value;
        }
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        var pins = group[0];
        var mask = ((~pins >> 2) & 16) | 15;
        var high = ((pins & (6 | ((pins >> 6) & 1))) << 4) | ((pins & 16) << 3);
        var mode = group[3] & 3;
        if (mode == 0)
        {
            return high | (bank & mask);
        }
        var slot = (address >> 13) & 3;
        if (mode != 3)
        {
            slot &= 1;
        }
        return (high | (Registers[6] & mask)) + slot;
    }

    public override int CharacterOffset(int address)
    {
        var pins = group[0];
        var high = (~pins & group[2] & 128) | ((pins << 4) & pins & 128) |
            ((pins << 3) & 256) | ((pins << 5) & 512);
        var bank = (group[3] & 16) switch
        {
            0 => CharacterBank(address) & ((pins & 128) - 1),
            _ => ((group[2] & 15) << 3) | (address >> 10)
        };
        return (((bank | high) << 10) | (address & 1023)) & CharacterMask;
    }
}

internal sealed class Mapper208(NromCartridge cartridge) : Mmc3(cartridge)
{
    public bool ProtectionEnabled => Cartridge.Submapper == 0;
    private readonly byte[] protection = new byte[4];
    private int outer = 3;
    private int key;
    private bool vertical = true;

    public override bool Vertical => Cartridge.Submapper switch
    {
        1 => base.Vertical,
        _ => vertical
    };

    protected override int OuterProgram(int bank, ushort address)
    {
        var start = Cartridge.Submapper switch
        {
            1 => Registers[6] & ~3,
            _ => outer << 2
        };
        return start | ((address >> 13) & 3);
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5800 and < 0x6000 when Cartridge.Submapper == 0 => protection[address & 3],
        _ => null
    };

    private int ProtectionKey(int value)
    {
        var mix = ((value & 1) << 4) | ((value & 2) << 5) | ((value & 16) >> 1) | (value >> 7);
        return (value & 0x48) switch
        {
            0 => 0x59,
            8 => mix ^ 0x59,
            64 => mix,
            _ => 0
        };
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (Cartridge.Submapper != 0)
        {
            return false;
        }
        switch (address & 0xF800)
        {
            case 0x4800 or 0x6800:
                outer = (value & 1) | ((value >> 3) & 2);
                vertical = (value & 32) == 0;
                break;
            case 0x5000:
                key = ProtectionKey(value);
                break;
            case 0x5800:
                protection[address & 3] = (byte)(value ^ key);
                break;
            default:
                return false;
        }
        return true;
    }
}

internal sealed class Mapper217(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int mode;
    private int group = 255;
    private bool scrambled = true;
    private bool pending;

    public override void SoftReset()
    {
        mode = 0;
        group = 255;
        scrambled = true;
        pending = false;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if ((mode & 128) != 0)
        {
            bank = ((mode & 15) << 1) | ((address >> 13) & 1);
        }
        var inner = (group & 8) switch
        {
            0 => (bank & 15) | (group & 16),
            _ => bank & 31
        };
        return inner | ((group & 3) << 5);
    }

    protected override int OuterCharacter(int bank)
    {
        if ((group & 8) == 0)
        {
            bank = (bank & 127) | ((group & 16) << 3);
        }
        return bank | ((group & 3) << 8);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case 0x5000:
                mode = value;
                break;
            case 0x5001:
                group = value;
                break;
            case 0x5007:
                scrambled = value != 0;
                break;
            default:
                return false;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (scrambled)
        {
            switch (address & 0xE001)
            {
                case 0x8000:
                    address = 0xC000;
                    break;
                case 0x8001:
                    ReadOnlySpan<byte> commands = [0, 6, 3, 7, 5, 2, 4, 1];
                    value = (byte)((value & 0xC0) | commands[value & 7]);
                    pending = true;
                    address = 0x8000;
                    break;
                case 0xA000:
                    if (!pending || ((mode & 128) != 0 && (Selection & 7) >= 6))
                    {
                        return;
                    }
                    pending = false;
                    address = 0x8001;
                    break;
                case 0xA001:
                    address = 0xA000;
                    break;
            }
        }
        base.Write(address, value, cycle);
    }
}

internal sealed class Mapper219(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly int[] programs = [252, 253, 254, 255];
    private readonly int[] characters = [0, 1, 2, 3, 4, 5, 6, 7];
    private int program;
    private int character;
    private int high;

    protected override int OuterProgram(int bank, ushort address) => programs[(address >> 13) & 3];
    public override int CharacterOffset(int address) => ((characters[address >> 10] << 10) | (address & 1023)) & CharacterMask;

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address >= 0xA000)
        {
            base.Write(address, value, cycle);
            return;
        }
        switch (address & 3)
        {
            case 0:
                program = 0;
                character = value;
                break;
            case 1 when program is >= 0x23 and <= 0x26:
                programs[0x26 - program] = ReverseSix(value) & 15;
                break;
            case 1:
                WriteCharacter(value);
                break;
            case 2:
                program = value;
                character = 0;
                break;
        }
    }

    private void WriteCharacter(byte value)
    {
        switch (character)
        {
            case 8 or 10 or 14 or 18 or 22 or 26 or 30:
                high = (value & 15) << 4;
                break;
            case 9 or 11 or 12 or 13 or 15:
                var slot = (character >> 1) - 4;
                var low = (slot & 1) switch
                {
                    0 => (value >> 1) & 14,
                    _ => (value >> 1) | 1
                };
                characters[slot] = high | low;
                break;
            case 16 or 17 or 20 or 21 or 24 or 25 or 28 or 29:
                characters[character >> 2] = high | ((value >> 1) & 15);
                break;
        }
    }
}

internal sealed class Coolboy(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] group = new byte[4];

    public override void SoftReset() => Array.Clear(group);

    public override bool WriteLow(ushort address, byte value)
    {
        var selected = Cartridge.Submapper switch
        {
            1 => address is >= 0x5000 and < 0x6000,
            _ => address is >= 0x6000 and < 0x7000
        };
        var register = address & 7;
        if (!selected || register >= group.Length)
        {
            return false;
        }
        if ((group[3] & 0x90) != 0x80)
        {
            group[register] = value;
        }
        return address < 0x6000 || Cartridge.ProgramRamSize == 0;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        var slot = (address >> 13) & 3;
        var mask = (63 | (group[1] & 64) | ((group[1] & 32) << 2)) ^
            ((group[0] & 64) >> 2) ^ ((group[1] & 128) >> 2);
        var outer = (group[0] & 7) | ((group[1] & 16) >> 1) |
            ((group[1] & 12) << 2) | ((group[0] & 48) << 2);
        if ((group[3] & 64) != 0 && (Selection & 64) != 0 && slot is 1 or 3 && (slot == 3 || bank >= 254))
        {
            bank = 0;
        }
        var low = 0;
        if ((group[3] & 16) != 0)
        {
            mask &= 0xF0;
            low = (group[1] & 2) switch
            {
                0 => (group[3] & 14) | (slot & 1),
                _ => (group[3] & 12) | slot
            };
        }
        return ((outer << 4) & ~mask) | (bank & mask) | low;
    }

    public override int CharacterOffset(int address)
    {
        var mask = 255 ^ (group[0] & 128);
        var bank = CharacterBank(address);
        var page = CharacterPage(address);
        if ((group[3] & 64) != 0 && page < 4)
        {
            if ((page & 1) != 0)
            {
                bank = 0;
            }
            else if ((group[3] & 16) == 0)
            {
                bank = Registers[page >> 1];
            }
        }
        if ((group[3] & 16) != 0)
        {
            bank = (bank & 128) | ((group[2] & 15) << 3) | (address >> 10);
        }
        bank = (bank & mask) | (((group[0] & 8) << 4) & ~mask);
        return ((bank << 10) | (address & 1023)) & CharacterMask;
    }
}

internal sealed class Mapper291(NromCartridge cartridge) : Mmc3(cartridge)
{
    private byte outer;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        outer = value;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if ((outer & 32) != 0)
        {
            bank = ((outer & 6) << 1) | ((address >> 13) & 3);
        }
        return ((outer & 64) >> 2) | (bank & 15);
    }

    protected override int OuterCharacter(int bank) => ((outer & 64) << 2) | (bank & 255);
}

internal sealed class Realtec432(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int outer;
    private bool pads;

    public override bool MapsProgram(ushort address) => !pads;
    public override byte ReadHigh(ushort address, byte openBus) => 0;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !RamWritable)
        {
            return false;
        }
        if ((address & 1) == 0)
        {
            pads = (value & 1) != 0 && Cartridge.Submapper != 4;
        }
        else
        {
            outer = value;
        }
        return true;
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        if ((outer & 64) != 0)
        {
            bank = Registers[6 + ((address >> 13) & 1)];
        }
        else if ((outer & 128) != 0 && Cartridge.Submapper == 0)
        {
            bank = (Registers[6] & ~3) | ((address >> 13) & 3);
        }
        if ((outer & 2) != 0)
        {
            bank = (bank & 15) | ((outer & 1) << 4);
        }
        return (bank & 31) | ((outer & 48) << 1);
    }

    protected override int OuterCharacter(int bank)
    {
        if ((outer & 4) != 0)
        {
            bank = (bank & 127) | ((outer & 1) << 7);
        }
        return (bank & 255) | ((outer & 8) << 5) | ((outer & 32) << 4);
    }
}

internal sealed class Sachen512(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int mode;
    public override bool RamEnabled => true;
    public override bool RamWritable => true;
    public override int? NamePage(int quadrant) => mode switch
    {
        1 => quadrant + 2,
        _ => null
    };

    public override int CharacterOffset(int address)
    {
        if ((mode & 2) != 0)
        {
            return Cartridge.CharacterRom.Length + ((CharacterBank(address) & 7) << 10) + (address & 1023);
        }
        return base.CharacterOffset(address);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if ((address & 0xC100) != 0x4100)
        {
            return false;
        }
        mode = value & 3;
        return true;
    }
}
