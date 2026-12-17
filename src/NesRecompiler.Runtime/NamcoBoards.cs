namespace NesRecompiler.Runtime;

internal enum NamcoVariant
{
    Namco163,
    Namco175,
    Namco340,
    Unknown
}

internal sealed class Namco163(NromCartridge cartridge) : QuadrantMapper(cartridge)
{
    private readonly byte[] soundRam = new byte[128];
    private NamcoVariant variant = NamcoVariant.Namco163;
    private NamcoVariant ramLayout = NamcoVariant.Namco163;
    private bool notNamco340;
    private byte writeProtect;
    private int counter;
    private bool interrupt;
    private int soundAddress;
    private bool soundIncrement;

    public override bool Interrupt => interrupt;
    public override bool RamEnabled => ramLayout is NamcoVariant.Namco163 or NamcoVariant.Namco175;

    public override void ClockCpu()
    {
        if ((counter & 0x8000) == 0 || (counter & 0x7FFF) == 0x7FFF)
        {
            return;
        }
        counter++;
        if ((counter & 0x7FFF) == 0x7FFF)
        {
            interrupt = true;
        }
    }

    public override byte? ReadLow(ushort address) => (address & 0xF800) switch
    {
        0x4800 => ReadSound(),
        0x5000 => (byte)counter,
        0x5800 => (byte)(counter >> 8),
        _ => null
    };

    private byte ReadSound()
    {
        var value = soundRam[soundAddress];
        AdvanceSound();
        return value;
    }

    private void AdvanceSound()
    {
        if (soundIncrement)
        {
            soundAddress = (soundAddress + 1) & 0x7F;
        }
    }

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address & 0xF800)
        {
            case 0x4800:
                SelectVariant(NamcoVariant.Namco163);
                soundRam[soundAddress] = value;
                AdvanceSound();
                return true;
            case 0x5000:
                SelectVariant(NamcoVariant.Namco163);
                counter = (counter & 0xFF00) | value;
                interrupt = false;
                return true;
            case 0x5800:
                SelectVariant(NamcoVariant.Namco163);
                counter = (counter & 0x00FF) | (value << 8);
                interrupt = false;
                return true;
            case < 0x6000:
                return false;
        }
        notNamco340 = true;
        if (variant == NamcoVariant.Namco340)
        {
            SelectVariant(NamcoVariant.Unknown);
        }
        return !Writable(address);
    }

    private bool Writable(ushort address) => ramLayout switch
    {
        NamcoVariant.Namco163 => (writeProtect & 0x40) != 0 && (writeProtect & (1 << ((address >> 11) & 3))) == 0,
        NamcoVariant.Namco175 => (writeProtect & 1) != 0,
        _ => false
    };

    private void SelectVariant(NamcoVariant selected)
    {
        if (!notNamco340 || selected != NamcoVariant.Namco340)
        {
            variant = selected;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var register = address & 0xF800;
        switch (register)
        {
            case < 0xC000:
                SetCharacter1((register - 0x8000) >> 11, value);
                break;
            case < 0xE000:
                WriteNameRegister(register, value);
                break;
            case 0xE000:
                WriteFirstProgram(value);
                break;
            case 0xE800:
                SetProgram8(1, value & 0x3F);
                break;
            case 0xF000:
                SetProgram8(2, value & 0x3F);
                break;
            default:
                SelectVariant(NamcoVariant.Namco163);
                if (variant == NamcoVariant.Namco163)
                {
                    writeProtect = value;
                    ramLayout = variant;
                    soundAddress = value & 0x7F;
                    soundIncrement = (value & 0x80) != 0;
                }
                break;
        }
    }

    private void WriteNameRegister(int register, byte value)
    {
        if (register >= 0xC800)
        {
            SelectVariant(NamcoVariant.Namco163);
        }
        else if (variant != NamcoVariant.Namco163)
        {
            SelectVariant(NamcoVariant.Namco175);
        }
        if (variant == NamcoVariant.Namco175)
        {
            writeProtect = value;
            ramLayout = variant;
            return;
        }
        SetNamePage((register - 0xC000) >> 11, value & 1);
    }

    private void WriteFirstProgram(byte value)
    {
        if ((value & 0x80) != 0 || ((value & 0x40) != 0 && variant != NamcoVariant.Namco163))
        {
            SelectVariant(NamcoVariant.Namco340);
        }
        SetProgram8(0, value & 0x3F);
        if (variant == NamcoVariant.Namco340)
        {
            Mirroring = (value >> 6) switch
            {
                0 => Mirroring.ScreenLow,
                1 => Mirroring.Vertical,
                2 => Mirroring.Horizontal,
                _ => Mirroring.ScreenHigh
            };
        }
    }
}

internal sealed class Namco108 : BankedMapper
{
    private readonly byte[] registers = [0, 2, 4, 5, 6, 7, 0, 1];
    private int selected;

    public Namco108(NromCartridge cartridge) : base(cartridge) => Update();

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Cartridge.MapperNumber == 154)
        {
            Mirroring = (value & 0x40) switch
            {
                0 => Mirroring.ScreenLow,
                _ => Mirroring.ScreenHigh
            };
        }
        if ((address & 1) == 0)
        {
            selected = value & 7;
            return;
        }
        registers[selected] = value;
        if (Cartridge.MapperNumber == 95)
        {
            var upper = (registers[0] >> 5) & 1;
            var lower = (registers[1] >> 5) & 1;
            SetNamePages(upper, upper, lower, lower);
        }
        Update();
    }

    private void Update()
    {
        SetProgram8(0, registers[6]);
        SetProgram8(1, registers[7]);
        if (Cartridge.MapperNumber == 76)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                SetCharacter2(slot, registers[2 + slot]);
            }
            return;
        }
        var split = Cartridge.MapperNumber is 88 or 154;
        var (lowMask, highBit) = split switch
        {
            true => (0x3F, 0x40),
            false => (0xFF, 0)
        };
        SetCharacter2(0, (registers[0] & lowMask) >> 1);
        SetCharacter2(1, (registers[1] & lowMask) >> 1);
        for (var slot = 0; slot < 4; slot++)
        {
            SetCharacter1(4 + slot, registers[2 + slot] | highBit);
        }
    }
}
