namespace NesRecompiler.Runtime;

internal sealed class Mapper042 : BankedMapper
{
    private int low;
    private int counter;
    private bool enabled;

    public Mapper042(NromCartridge cartridge) : base(cartridge) => SetProgram32(-1);

    public override int? LowProgramBank => low;
    public override bool Interrupt => counter >= 0x6000;

    public override void ClockCpu()
    {
        if (enabled)
        {
            counter = (counter + 1) & 0x7FFF;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE003)
        {
            case 0x8000 when !Cartridge.CharacterRom.IsEmpty:
                SetCharacter8(value & 15);
                break;
            case 0xE000:
                low = value & 15;
                break;
            case 0xE001:
                SetMirroring((value >> 3) & 1);
                break;
            case 0xE002:
                enabled = value == 2;
                if (!enabled)
                {
                    counter = 0;
                }
                break;
        }
    }
}

internal sealed class Mapper043 : BankedMapper
{
    private int low = 2;
    private int remaining = -1;

    public Mapper043(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram8(0, 1);
        SetProgram8(1, 0);
        SetProgram8(2, 0);
        SetProgram8(3, 9);
    }

    public override bool Interrupt => remaining == 0;

    public override int? LowProgramBank => low;

    public override int? LowProgramOffset(ushort address) => address switch
    {
        >= 0x5000 and < 0x6000 => (65536 + (address & 4095)) % Cartridge.ProgramRom.Length,
        _ => base.LowProgramOffset(address)
    };

    public override void ClockCpu()
    {
        if (remaining > 0)
        {
            remaining--;
        }
    }

    public override void Write(ushort address, byte value, long cycle) => WriteLow(address, value);

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address & 0xF1FF)
        {
            case 0x4022:
                ReadOnlySpan<byte> banks = [4, 3, 5, 3, 6, 3, 7, 3];
                SetProgram8(2, banks[value & 7]);
                break;
            case 0x4120:
                low = 2 - ((value & 1) << 1);
                SetProgram8(3, 9 - (value & 1));
                break;
            case 0x4122 or 0x8122:
                remaining = (value & 1) switch
                {
                    0 => -1,
                    _ => 4096
                };
                break;
            default:
                return false;
        }
        return true;
    }
}

internal sealed class Sunsoft3(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private ushort counter;
    private bool lowByte;
    private bool enabled;
    private bool interrupt;

    public override bool Interrupt => interrupt;

    public override void ClockCpu()
    {
        if (enabled && counter-- == 0)
        {
            enabled = false;
            interrupt = true;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xF800)
        {
            case 0x8800 or 0x9800 or 0xA800 or 0xB800:
                SetCharacter2((address >> 12) & 3, value);
                break;
            case 0xC800:
                counter = lowByte switch
                {
                    true => (ushort)((counter & 0xFF00) | value),
                    false => (ushort)((counter & 255) | (value << 8))
                };
                lowByte = !lowByte;
                break;
            case 0xD800:
                enabled = (value & 16) != 0;
                lowByte = false;
                interrupt = false;
                break;
            case 0xE800:
                SetMirroring(value);
                break;
            case 0xF800:
                SetProgram16(0, value);
                break;
        }
    }
}

internal sealed class Mapper091(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] pairs = [0, 1, 2, 3];

    public override bool Vertical => Cartridge.VerticalMirroring;

    public override int CharacterOffset(int address) => ((pairs[address >> 11] << 11) | (address & 2047)) & CharacterMask;

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address & 0x7003)
        {
            case >= 0x6000 and <= 0x6003:
                pairs[address & 3] = value;
                break;
            case 0x7000 or 0x7001:
                Registers[6 + (address & 1)] = (byte)(value & 15);
                break;
            case 0x7002:
                base.Write(0xE000, value, 0);
                break;
            case 0x7003:
                base.Write(0xC000, 7, 0);
                base.Write(0xC001, value, 0);
                base.Write(0xE001, value, 0);
                break;
            default:
                return false;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Mapper117 : Mmc3
{
    private readonly int[] programs = new int[4];
    private readonly byte[] characters = [0, 1, 2, 3, 4, 5, 6, 7];
    private int reload;
    private int remaining;
    private bool enabled;
    private bool interrupt;
    private bool vertical;

    public Mapper117(NromCartridge cartridge) : base(cartridge)
    {
        for (var index = 0; index < 4; index++)
        {
            programs[index] = cartridge.ProgramRom.Length / 8192 - 4 + index;
        }
        vertical = cartridge.VerticalMirroring;
    }

    public override bool Vertical => vertical;
    public override bool Interrupt => interrupt;
    protected override int OuterProgram(int bank, ushort address) => programs[(address >> 13) & 3];
    public override int CharacterOffset(int address) => ((characters[address >> 10] << 10) | (address & 1023)) & CharacterMask;

    protected override void ClockCounter()
    {
        if (enabled && remaining > 0 && --remaining == 0)
        {
            interrupt = true;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case >= 0x8000 and <= 0x8003:
                programs[address & 3] = value;
                break;
            case >= 0xA000 and <= 0xA007:
                characters[address & 7] = value;
                break;
            case 0xC001:
                reload = value;
                break;
            case 0xC002:
                interrupt = false;
                break;
            case 0xC003:
                remaining = reload;
                break;
            case 0xD000:
                vertical = (value & 1) == 0;
                break;
            case 0xE000:
                enabled = (value & 1) != 0;
                interrupt = false;
                break;
        }
    }
}

internal sealed class Kaiser202(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private int reload;
    private ushort counter;
    private bool enabled;
    private bool interrupt;
    private int register;
    private int low;
    private bool rom;

    public override int? LowProgramBank => rom switch
    {
        true => low,
        false => null
    };
    public override bool Interrupt => interrupt;

    public override void ClockCpu()
    {
        if (enabled && ++counter == 65535)
        {
            enabled = false;
            interrupt = true;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address >> 12)
        {
            case >= 8 and <= 11:
                var shift = ((address >> 12) & 3) * 4;
                reload = (reload & ~(15 << shift)) | ((value & 15) << shift);
                break;
            case 12:
                enabled = (value & 2) != 0;
                if (enabled)
                {
                    counter = (ushort)reload;
                }
                interrupt = false;
                break;
            case 13:
                interrupt = false;
                break;
            case 14:
                register = value & 7;
                break;
            case 15 when register is >= 1 and <= 3:
                SetProgram8(register - 1, value & 15);
                break;
            case 15 when register == 4:
                low = value & 15;
                break;
            case 15 when register == 5:
                rom = (value & 4) != 0;
                break;
        }
    }
}

internal sealed class Waixing253(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly int[] pages = new int[8];
    private bool forceRom;
    private byte reload;
    private byte counter;
    private bool enabled;
    private int divider;
    private bool interrupt;

    public override bool Interrupt => interrupt;

    public override int CharacterOffset(int address)
    {
        var page = pages[address >> 10];
        if (!forceRom && (page & 255) is 4 or 5)
        {
            return Cartridge.CharacterRom.Length + ((page & 1) << 10) + (address & 1023);
        }
        return base.CharacterOffset(address);
    }

    public override void ClockCpu()
    {
        if (enabled && ++divider == 114)
        {
            divider = 0;
            if (++counter == 0)
            {
                counter = reload;
                interrupt = true;
            }
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case 0x8010:
                SetProgram8(0, value);
                break;
            case 0xA010:
                SetProgram8(1, value);
                break;
            case 0x9400:
                SetMirroring(value);
                break;
            case >= 0xB000 and <= 0xE00C:
                var slot = ((((address >> 8) | (address & 8)) >> 3) + 2) & 7;
                pages[slot] = (address & 4) switch
                {
                    0 => (pages[slot] & 0xFF0) | value,
                    _ => (pages[slot] & 15) | (value << 4)
                };
                if (slot == 0 && (pages[0] & 255) is 0x88 or 0xC8)
                {
                    forceRom = (pages[0] & 255) == 0x88;
                }
                SetCharacter1(slot, pages[slot]);
                break;
            case 0xF000:
                reload = (byte)((reload & 240) | (value & 15));
                interrupt = false;
                break;
            case 0xF004:
                reload = (byte)((reload & 15) | (value << 4));
                interrupt = false;
                break;
            case 0xF008:
                counter = reload;
                divider = 0;
                enabled = (value & 2) != 0;
                interrupt = false;
                break;
        }
    }
}
