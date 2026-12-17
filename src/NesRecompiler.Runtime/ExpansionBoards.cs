namespace NesRecompiler.Runtime;

internal sealed class WaixingProgram : BankedMapper
{
    private readonly byte[] registers = [3, 0, 0, 7];

    public WaixingProgram(NromCartridge cartridge) : base(cartridge)
    {
        if (cartridge.MapperNumber == 164)
        {
            registers[0] = 15;
        }
        SetProgram32(registers[0]);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or >= 0x6000)
        {
            return false;
        }
        registers[(address >> 8) & 3] = value;
        if (Cartridge.MapperNumber == 164)
        {
            SetProgram32(((registers[1] & 15) << 4) | (registers[0] & 15));
        }
        else
        {
            var low = (registers[3] & 5) switch
            {
                0 => (registers[0] & 12) | (registers[1] & 2),
                1 => registers[0] & 12,
                4 => (registers[0] & 14) | ((registers[1] >> 1) & 1),
                _ => registers[0] & 15
            };
            SetProgram32(((registers[2] & 15) << 4) | low);
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class DaouInfosys : BankedMapper
{
    private readonly int[] pages = new int[8];

    public DaouInfosys(NromCartridge cartridge) : base(cartridge)
    {
        Mirroring = Mirroring.ScreenLow;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case >= 0xC000 and <= 0xC00F:
                var slot = (address & 3) | ((address >> 1) & 4);
                pages[slot] = (address & 4) switch
                {
                    0 => (pages[slot] & 0xFF00) | value,
                    _ => (pages[slot] & 255) | (value << 8)
                };
                SetCharacter1(slot, pages[slot]);
                break;
            case 0xC010:
                SetProgram16(0, value);
                break;
            case 0xC014:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
        }
    }
}

internal sealed class CnromProtect(NromCartridge cartridge) : BankedMapper(cartridge)
{
    public bool Enabled { get; private set; } = true;

    public override void Write(ushort address, byte value, long cycle)
    {
        value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        Enabled = (value & 15) != 0 && value != 0x13;
    }
}

internal sealed class Sunsoft4 : BankedMapper
{
    private readonly int[] nameBanks = new int[2];
    private bool characterNames;
    private bool ramEnabled;
    public override bool RamEnabled => ramEnabled;

    public Sunsoft4(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(1, 7);
    }

    public int? NameOffset(int location)
    {
        if (!characterNames || Cartridge.CharacterRom.IsEmpty)
        {
            return null;
        }
        var page = Mirroring switch
        {
            Mirroring.ScreenLow => 0,
            Mirroring.ScreenHigh => 1,
            Mirroring.Vertical => (location >> 10) & 1,
            _ => (location >> 11) & 1
        };
        return ((nameBanks[page] % CharacterBankCount1) << 10) | (location & 1023);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address >> 12)
        {
            case < 12:
                SetCharacter2((address >> 12) & 3, value);
                break;
            case 12 or 13:
                nameBanks[(address >> 12) & 1] = value | 0x80;
                break;
            case 14:
                characterNames = (value & 16) != 0;
                Mirroring = (value & 3) switch
                {
                    0 => Mirroring.Vertical,
                    1 => Mirroring.Horizontal,
                    2 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 15:
                ramEnabled = (value & 16) != 0;
                SetProgram16(0, value & 7);
                break;
        }
    }
}

internal sealed class Mmc4 : BankedMapper
{
    private readonly int[] pages = new int[4];
    private readonly int[] latches = [1, 1];

    public Mmc4(NromCartridge cartridge) : base(cartridge)
    {
        if (cartridge.MapperNumber == 9)
        {
            SetProgram8(1, -3);
        }
    }

    public void PatternRead(int address)
    {
        var side = (address >> 12) & 1;
        if (Cartridge.MapperNumber == 9 && side == 0 && (address & 7) != 0)
        {
            return;
        }
        switch (address & 0xFF8)
        {
            case 0xFD8:
                latches[side] = 0;
                break;
            case 0xFE8:
                latches[side] = 1;
                break;
        }
    }

    public override int CharacterOffset(int address)
    {
        var side = address >> 12;
        var bank = pages[2 * side + latches[side]];
        return ((bank << 12) | (address & 4095)) % (CharacterBankCount1 * 1024);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address >> 12)
        {
            case 10 when Cartridge.MapperNumber == 9:
                SetProgram8(0, value & 15);
                break;
            case 10:
                SetProgram16(0, value & 15);
                break;
            case >= 11 and <= 14:
                pages[(address >> 12) - 11] = value & 31;
                break;
            case 15:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
        }
    }
}
