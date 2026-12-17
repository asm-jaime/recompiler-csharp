namespace NesRecompiler.Runtime;

internal sealed class JalecoSs88006(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly int[] programs = new int[3];
    private readonly int[] characters = new int[8];
    private readonly int[] reloads = new int[4];
    private int counter;
    private int size;
    private bool enabled;
    private bool interrupt;

    public override bool Interrupt => interrupt;

    public override void ClockCpu()
    {
        if (!enabled)
        {
            return;
        }
        var mask = size switch
        {
            0 => 0xFFFF,
            1 => 0x0FFF,
            2 => 0x00FF,
            _ => 0x000F
        };
        var next = ((counter & mask) - 1) & 0xFFFF;
        if (next == 0)
        {
            interrupt = true;
        }
        counter = (counter & ~mask & 0xFFFF) | (next & mask);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var upper = (address & 1) != 0;
        var nibble = value & 0x0F;
        var register = address & 0xF003;
        switch (register)
        {
            case < 0x9000:
                programs[(register >> 1) & 1] = Merge(programs[(register >> 1) & 1], nibble, upper);
                SetProgram8((register >> 1) & 1, programs[(register >> 1) & 1]);
                break;
            case <= 0x9001:
                programs[2] = Merge(programs[2], nibble, upper);
                SetProgram8(2, programs[2]);
                break;
            case < 0xA000:
                break;
            case < 0xE000:
                var slot = (((register >> 12) - 0xA) << 1) | ((register >> 1) & 1);
                characters[slot] = Merge(characters[slot], nibble, upper);
                SetCharacter1(slot, characters[slot]);
                break;
            case < 0xF000:
                reloads[register & 3] = nibble;
                break;
            case 0xF000:
                interrupt = false;
                counter = reloads[0] | (reloads[1] << 4) | (reloads[2] << 8) | (reloads[3] << 12);
                break;
            case 0xF001:
                interrupt = false;
                enabled = (nibble & 1) != 0;
                size = nibble switch
                {
                    >= 8 => 3,
                    >= 4 => 2,
                    >= 2 => 1,
                    _ => 0
                };
                break;
            case 0xF002:
                Mirroring = (nibble & 3) switch
                {
                    0 => Mirroring.Horizontal,
                    1 => Mirroring.Vertical,
                    2 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
        }
    }

    private int Merge(int current, int nibble, bool upper) => upper switch
    {
        true => (current & 0x0F) | (nibble << 4),
        false => (current & 0xF0) | nibble
    };
}

internal sealed class SunsoftFme7(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private int command;
    private byte ram;
    private bool enabled;
    private bool counting;
    private int counter;
    private bool interrupt;

    public override bool Interrupt => interrupt;
    public override bool RamEnabled => (ram & 0xC0) == 0xC0;
    public override int RamBank => (ram & 0x3F) % Math.Max(1, Cartridge.ProgramRamSize / 8192);
    private bool RomAtLow => (ram & 0x40) == 0;

    public override void ClockCpu()
    {
        if (!counting)
        {
            return;
        }
        counter = (counter - 1) & 0xFFFF;
        if (counter == 0xFFFF && enabled)
        {
            interrupt = true;
        }
    }

    public override byte? ReadLow(ushort address)
    {
        if (address < 0x6000 || !RomAtLow)
        {
            return null;
        }
        var bank = (ram & 0x3F) % ProgramBankCount8;
        return Cartridge.ProgramRom.Span[(bank << 13) | (address & 0x1FFF)];
    }

    public override bool WriteLow(ushort address, byte value) => address >= 0x6000 && RomAtLow;

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE000)
        {
            case 0x8000:
                command = value & 0x0F;
                break;
            case 0xA000:
                Execute(value);
                break;
        }
    }

    private void Execute(byte value)
    {
        switch (command)
        {
            case < 8:
                SetCharacter1(command, value);
                break;
            case 8:
                ram = value;
                break;
            case < 0x0C:
                SetProgram8(command - 9, value & 0x3F);
                break;
            case 0x0C:
                Mirroring = (value & 3) switch
                {
                    0 => Mirroring.Vertical,
                    1 => Mirroring.Horizontal,
                    2 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 0x0D:
                enabled = (value & 1) != 0;
                counting = (value & 0x80) != 0;
                interrupt = false;
                break;
            case 0x0E:
                counter = (counter & 0xFF00) | value;
                break;
            default:
                counter = (counter & 0xFF) | (value << 8);
                break;
        }
    }
}

internal sealed class IremG101 : BankedMapper
{
    private readonly int[] programs = new int[2];
    private int mode;

    public IremG101(NromCartridge cartridge) : base(cartridge)
    {
        if (cartridge.Submapper == 1)
        {
            Mirroring = Mirroring.ScreenLow;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xF000)
        {
            case 0x8000:
                programs[0] = value & 0x1F;
                break;
            case 0x9000:
                mode = (value >> 1) & 1;
                if (Cartridge.Submapper == 1)
                {
                    mode = 0;
                }
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0xA000:
                programs[1] = value & 0x1F;
                break;
            case 0xB000:
                SetCharacter1(address & 7, value);
                break;
        }
        Update();
    }

    private void Update()
    {
        if (mode == 0)
        {
            SetProgram8(0, programs[0]);
            SetProgram8(2, -2);
        }
        else
        {
            SetProgram8(0, -2);
            SetProgram8(2, programs[0]);
        }
        SetProgram8(1, programs[1]);
    }
}

internal sealed class IremH3001 : BankedMapper
{
    private bool enabled;
    private int counter;
    private int reload;
    private bool interrupt;

    public IremH3001(NromCartridge cartridge) : base(cartridge) => SetProgram8(2, 0xFE);

    public override bool Interrupt => interrupt;

    public override void ClockCpu()
    {
        if (!enabled)
        {
            return;
        }
        counter = (counter - 1) & 0xFFFF;
        if (counter == 0)
        {
            enabled = false;
            interrupt = true;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case 0x8000:
                SetProgram8(0, value);
                break;
            case 0x9001:
                Mirroring = (value & 0x80) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0x9003:
                enabled = (value & 0x80) != 0;
                interrupt = false;
                break;
            case 0x9004:
                counter = reload;
                interrupt = false;
                break;
            case 0x9005:
                reload = (reload & 0x00FF) | (value << 8);
                break;
            case 0x9006:
                reload = (reload & 0xFF00) | value;
                break;
            case 0xA000:
                SetProgram8(1, value);
                break;
            case >= 0xB000 and <= 0xB007:
                SetCharacter1(address & 7, value);
                break;
            case 0xC000:
                SetProgram8(2, value);
                break;
        }
    }
}
