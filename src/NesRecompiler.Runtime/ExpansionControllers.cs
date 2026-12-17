namespace NesRecompiler.Runtime;

internal sealed class Namco210(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private bool enabled;
    private bool Namco175 => Cartridge.Submapper == 1 || Cartridge.Submapper == 0 && Cartridge.BatteryBacked;
    public override bool RamEnabled => Namco175 && enabled;

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case < 0xC000:
                SetCharacter1((address >> 11) & 7, value);
                break;
            case < 0xC800 when Namco175:
                enabled = (value & 1) != 0;
                break;
            case >= 0xE000 and < 0xF800:
                SetProgram8((address >> 11) & 3, value & 63);
                if (address < 0xE800 && !Namco175)
                {
                    Mirroring = (value >> 6) switch
                    {
                        0 => Mirroring.ScreenLow,
                        1 => Mirroring.Vertical,
                        2 => Mirroring.ScreenHigh,
                        _ => Mirroring.Horizontal
                    };
                }
                break;
        }
    }
}

internal sealed class Block355(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private int remaining;
    public override bool Interrupt => remaining is > 0 and <= 16;

    public override void ClockCpu()
    {
        if (remaining > 0)
        {
            remaining--;
        }
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address == 0x4E00)
        {
            remaining = 17;
        }
        return address is 0x4800 or 0x4900 or 0x4A00 or 0x4E00;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Yc0309 : BankedMapper
{
    private int mode;
    private int program;

    public Yc0309(NromCartridge cartridge) : base(cartridge) => SoftReset();

    public override void SoftReset()
    {
        program = 0;
        mode = 0;
        SetProgram32(3);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        var data = (int)value;
        if ((mode & 1) == 0)
        {
            data = (value & 0xFC) | ((value & 1) << 1) | ((value & 2) >> 1);
        }
        switch (address >> 8)
        {
            case 0x50:
                program = (program & 48) | (data & 15);
                break;
            case 0x51 or 0x55:
                program = (program & 15) | ((data & 3) << 4);
                break;
            case 0x52:
                return true;
            case 0x53:
                mode = value;
                break;
            default:
                return false;
        }
        SetProgram32((mode & 4) switch
        {
            0 => program | 3,
            _ => program
        });
        return true;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5500 and < 0x5600 => 4,
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) { }
}
