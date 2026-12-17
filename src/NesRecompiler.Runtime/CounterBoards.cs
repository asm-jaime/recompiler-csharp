namespace NesRecompiler.Runtime;

internal sealed class FrontFareast : BankedMapper
{
    private int counter;
    private bool enabled;
    private bool pending;
    private bool combined = true;
    public override bool Interrupt => pending;

    public FrontFareast(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(1, 7);
    }

    public override void ClockCpu()
    {
        if (enabled && ++counter == 65536)
        {
            counter = 0;
            enabled = false;
            pending = true;
        }
    }

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case 0x42FE:
                combined = (value & 0x80) == 0;
                Mirroring = (value & 16) switch
                {
                    0 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 0x42FF:
                Mirroring = (value & 16) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0x4501:
                enabled = false;
                pending = false;
                break;
            case 0x4502:
                counter = (counter & 0xFF00) | value;
                pending = false;
                break;
            case 0x4503:
                counter = (counter & 255) | (value << 8);
                enabled = true;
                pending = false;
                break;
            default:
                return false;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (combined || Cartridge.CharacterRom.IsEmpty)
        {
            SetProgram16(0, value >> 2);
            value &= 3;
        }
        SetCharacter8(value);
    }
}

internal sealed class Mapper083 : BankedMapper
{
    private readonly byte[] scratch = new byte[4];
    private readonly byte[] programs = new byte[3];
    private readonly byte[] characters = new byte[8];
    private bool paired;
    private bool individual;
    private int mode;
    private int bank;
    private int counter;
    private bool enabled;
    private bool pending;
    public override bool Interrupt => pending;

    public Mapper083(NromCartridge cartridge) : base(cartridge) => Update();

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
            pending = true;
            counter = 0xFFFF;
        }
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        0x5000 => 0,
        >= 0x5100 and <= 0x5103 => scratch[address & 3],
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5100 or > 0x5103)
        {
            return false;
        }
        scratch[address & 3] = value;
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case 0x8000 or 0xB000 or 0xB0FF or 0xB1FF:
                paired |= address == 0x8000;
                bank = value;
                mode |= 0x40;
                break;
            case 0x8100:
                mode = value | (mode & 0x40);
                break;
            case 0x8200:
                counter = (counter & 0xFF00) | value;
                pending = false;
                return;
            case 0x8201:
                counter = (counter & 255) | (value << 8);
                enabled = (mode & 0x80) != 0;
                return;
            case >= 0x8300 and <= 0x8302:
                programs[address & 3] = value;
                mode &= ~0x40;
                break;
            case >= 0x8310 and <= 0x8317:
                characters[address & 7] = value;
                individual |= address is >= 0x8312 and <= 0x8315;
                break;
            default:
                return;
        }
        Update();
    }

    private void Update()
    {
        Mirroring = (mode & 3) switch
        {
            0 => Mirroring.Vertical,
            1 => Mirroring.Horizontal,
            2 => Mirroring.ScreenLow,
            _ => Mirroring.ScreenHigh
        };
        if ((mode & 0x40) != 0)
        {
            SetProgram16(0, bank & 63);
            SetProgram16(1, (bank & 0x30) | 15);
        }
        else
        {
            for (var slot = 0; slot < 3; slot++)
            {
                SetProgram8(slot, programs[slot]);
            }
            SetProgram8(3, -1);
        }
        if (paired && !individual)
        {
            SetCharacter2(0, characters[0]);
            SetCharacter2(1, characters[1]);
            SetCharacter2(2, characters[6]);
            SetCharacter2(3, characters[7]);
        }
        else
        {
            for (var slot = 0; slot < 8; slot++)
            {
                SetCharacter1(slot, characters[slot] | ((bank & 0x30) << 4));
            }
        }
    }
}

internal sealed class Rambo1(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly byte[] registers = new byte[16];
    private readonly int[] names = [0, 1, 0, 1];
    private int selection;
    private bool enabled;
    private bool cpuMode;
    private bool finalClock;
    private bool reload;
    private int period;
    private int counter;
    private int divider;
    private int delay;
    private bool pending;
    private bool a12;
    private int lowCycles = 10;
    public override bool Interrupt => pending;

    public override void ClockCpu()
    {
        if (delay > 0 && --delay == 0)
        {
            pending = true;
        }
        if (!a12 && lowCycles < 10)
        {
            lowCycles++;
        }
        if ((cpuMode || finalClock) && ++divider == 4)
        {
            divider = 0;
            Tick(1);
            finalClock = false;
        }
    }

    public override void DriveA12(bool high)
    {
        if (!cpuMode && high && !a12 && lowCycles >= 10)
        {
            Tick(2);
        }
        if (a12 && !high)
        {
            lowCycles = 0;
        }
        a12 = high;
    }

    private void Tick(int interruptDelay)
    {
        if (reload || counter == 0)
        {
            counter = period + 1;
            if (reload && period > 1)
            {
                counter++;
            }
            reload = false;
        }
        counter = (counter - 1) & 255;
        if (counter == 0 && enabled)
        {
            delay = interruptDelay;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE001)
        {
            case 0x8000:
                selection = value;
                break;
            case 0x8001:
                registers[selection & 15] = value;
                if (Cartridge.MapperNumber == 158)
                {
                    var index = selection & 7;
                    if ((selection & 128) != 0 && index is >= 2 and <= 5)
                    {
                        names[index - 2] = value >> 7;
                    }
                    else if ((selection & 128) == 0 && index < 2)
                    {
                        names[2 * index] = value >> 7;
                        names[2 * index + 1] = value >> 7;
                    }
                    SetNamePages(names[0], names[1], names[2], names[3]);
                }
                Update();
                break;
            case 0xA000 when Cartridge.MapperNumber != 158:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0xC000:
                period = value;
                break;
            case 0xC001:
                finalClock = cpuMode && (value & 1) == 0;
                cpuMode = (value & 1) != 0;
                if (cpuMode)
                {
                    divider = 0;
                }
                reload = true;
                break;
            case 0xE000:
                enabled = false;
                pending = false;
                delay = 0;
                break;
            case 0xE001:
                enabled = true;
                break;
        }
    }

    private void Update()
    {
        var start = (selection >> 6) & 1;
        SetProgram8(start, registers[6]);
        SetProgram8(start + 1, registers[7]);
        SetProgram8(2 - start * 2, registers[15]);
        var swap = (selection >> 5) & 4;
        for (var pair = 0; pair < 2; pair++)
        {
            var slot = (pair * 2) ^ swap;
            SetCharacter1(slot, registers[pair]);
            var second = (selection & 0x20) switch
            {
                0 => registers[pair] + 1,
                _ => registers[8 + pair]
            };
            SetCharacter1(slot + 1, second);
        }
        for (var slot = 4; slot < 8; slot++)
        {
            SetCharacter1(slot ^ swap, registers[slot - 2]);
        }
    }
}
