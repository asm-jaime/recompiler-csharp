namespace NesRecompiler.Runtime;

internal sealed class VrcIrq
{
    private byte reload;
    private byte counter;
    private int prescaler;
    private bool enabled;
    private bool enabledAfterAcknowledge;
    private bool cycleMode;

    public bool Interrupt { get; private set; }

    public void Clock()
    {
        if (!enabled)
        {
            return;
        }
        prescaler -= 3;
        if (cycleMode || prescaler <= 0)
        {
            if (counter == 0xFF)
            {
                counter = reload;
                Interrupt = true;
            }
            else
            {
                counter++;
            }
            prescaler += 341;
        }
    }

    public void SetReload(byte value) => reload = value;

    public void SetReloadNibble(byte value, bool high)
    {
        if (high)
        {
            reload = (byte)((reload & 0x0F) | ((value & 0x0F) << 4));
        }
        else
        {
            reload = (byte)((reload & 0xF0) | (value & 0x0F));
        }
    }

    public void SetControl(byte value)
    {
        enabledAfterAcknowledge = (value & 1) != 0;
        enabled = (value & 2) != 0;
        cycleMode = (value & 4) != 0;
        if (enabled)
        {
            counter = reload;
            prescaler = 341;
        }
        Interrupt = false;
    }

    public void Acknowledge()
    {
        enabled = enabledAfterAcknowledge;
        Interrupt = false;
    }
}

internal enum VrcVariant
{
    Vrc2a,
    Vrc2b,
    Vrc2c,
    Vrc4a,
    Vrc4b,
    Vrc4c,
    Vrc4d,
    Vrc4e
}

internal sealed class Vrc2And4 : BankedMapper
{
    private readonly VrcIrq irq = new();
    private readonly byte[] lowCharacters = new byte[8];
    private readonly byte[] highCharacters = new byte[8];
    private readonly VrcVariant variant;
    private readonly bool heuristics;
    private int programLow;
    private int programHigh;
    private int programMode;
    private byte latch;

    public Vrc2And4(NromCartridge cartridge) : base(cartridge)
    {
        variant = (cartridge.MapperNumber, cartridge.Submapper) switch
        {
            (21, 2) => VrcVariant.Vrc4c,
            (21, _) => VrcVariant.Vrc4a,
            (22, _) => VrcVariant.Vrc2a,
            (23, 2) or (520, _) => VrcVariant.Vrc4e,
            (23, _) => VrcVariant.Vrc2b,
            (25, 2) => VrcVariant.Vrc4d,
            (25, 3) => VrcVariant.Vrc2c,
            _ => VrcVariant.Vrc4b
        };
        heuristics = cartridge.Submapper == 0 && cartridge.MapperNumber is not (22 or 520);
        Update();
    }

    private int activeCharacter;

    public override int ProgramOffset(ushort address)
    {
        var offset = base.ProgramOffset(address);
        if (Cartridge.MapperNumber == 520)
        {
            var outer = (lowCharacters[activeCharacter] & 8) << 15;
            return (outer | (offset & 0x3FFFF)) % Cartridge.ProgramRom.Length;
        }
        return offset;
    }

    public override int CharacterOffset(int address)
    {
        activeCharacter = (address >> 10) & 7;
        return base.CharacterOffset(address);
    }

    private bool IsVrc4 => variant >= VrcVariant.Vrc4a;
    private bool HasMicrowire => !heuristics && !IsVrc4 && Cartridge.ProgramRamSize == 0;
    public override bool Interrupt => irq.Interrupt;

    public override void ClockCpu()
    {
        if ((heuristics && Cartridge.MapperNumber != 22) || IsVrc4)
        {
            irq.Clock();
        }
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x6000 when HasMicrowire => (byte)(0x60 | latch),
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !HasMicrowire)
        {
            return false;
        }
        latch = (byte)(value & 1);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var register = Translate(address) & 0xF00F;
        switch (register)
        {
            case >= 0x8000 and <= 0x8006:
                programLow = value & 0x1F;
                break;
            case >= 0x9000 and <= 0x9001:
            case >= 0x9002 and <= 0x9003 when !IsVrc4:
                SetMirroring(value);
                break;
            case >= 0x9002 and <= 0x9003:
                programMode = (value >> 1) & 1;
                break;
            case >= 0xA000 and <= 0xA006:
                programHigh = value & 0x1F;
                break;
            case >= 0xB000 and <= 0xE006:
                StoreCharacter(register, value);
                break;
            case 0xF000:
                irq.SetReloadNibble(value, false);
                break;
            case 0xF001:
                irq.SetReloadNibble(value, true);
                break;
            case 0xF002:
                irq.SetControl(value);
                break;
            case 0xF003:
                irq.Acknowledge();
                break;
        }
        Update();
    }

    private void SetMirroring(byte value)
    {
        var mask = (heuristics || IsVrc4) switch
        {
            true => 3,
            false => 1
        };
        Mirroring = (value & mask) switch
        {
            0 => Mirroring.Vertical,
            1 => Mirroring.Horizontal,
            2 => Mirroring.ScreenLow,
            _ => Mirroring.ScreenHigh
        };
    }

    private void StoreCharacter(int register, byte value)
    {
        var index = ((((register >> 12) & 7) - 3) << 1) + ((register >> 1) & 1);
        if ((register & 1) == 0)
        {
            lowCharacters[index] = (byte)(value & 0x0F);
        }
        else
        {
            highCharacters[index] = (byte)(value & 0x1F);
        }
    }

    private void Update()
    {
        for (var slot = 0; slot < 8; slot++)
        {
            var page = lowCharacters[slot] | (highCharacters[slot] << 4);
            if (variant == VrcVariant.Vrc2a)
            {
                page >>= 1;
            }
            SetCharacter1(slot, page);
        }
        if (programMode == 0)
        {
            SetProgram8(0, programLow);
            SetProgram8(2, -2);
        }
        else
        {
            SetProgram8(0, -2);
            SetProgram8(2, programLow);
        }
        SetProgram8(1, programHigh);
        SetProgram8(3, -1);
    }

    private int Translate(ushort address)
    {
        var (low, high) = heuristics switch
        {
            true => variant switch
            {
                VrcVariant.Vrc2c or VrcVariant.Vrc4b or VrcVariant.Vrc4d =>
                    (Bit(address, 1) | Bit(address, 3), Bit(address, 0) | Bit(address, 2)),
                VrcVariant.Vrc4a or VrcVariant.Vrc4c =>
                    (Bit(address, 1) | Bit(address, 6), Bit(address, 2) | Bit(address, 7)),
                _ => (Bit(address, 0) | Bit(address, 2), Bit(address, 1) | Bit(address, 3))
            },
            false => variant switch
            {
                VrcVariant.Vrc2a or VrcVariant.Vrc2c or VrcVariant.Vrc4b => (Bit(address, 1), Bit(address, 0)),
                VrcVariant.Vrc4d => (Bit(address, 3), Bit(address, 2)),
                VrcVariant.Vrc4a => (Bit(address, 1), Bit(address, 2)),
                VrcVariant.Vrc4c => (Bit(address, 6), Bit(address, 7)),
                VrcVariant.Vrc4e => (Bit(address, 2), Bit(address, 3)),
                _ => (Bit(address, 0), Bit(address, 1))
            }
        };
        return (address & 0xFF00) | (high << 1) | low;
    }

    private int Bit(ushort address, int bit) => (address >> bit) & 1;
}

internal sealed class Vrc1(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly int[] characters = new int[2];

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xF000)
        {
            case 0x8000:
                SetProgram8(0, value);
                break;
            case 0x9000:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                characters[0] = (characters[0] & 0x0F) | ((value & 2) << 3);
                characters[1] = (characters[1] & 0x0F) | ((value & 4) << 2);
                break;
            case 0xA000:
                SetProgram8(1, value);
                break;
            case 0xC000:
                SetProgram8(2, value);
                break;
            case 0xE000:
                characters[0] = (characters[0] & 0x10) | (value & 0x0F);
                break;
            case 0xF000:
                characters[1] = (characters[1] & 0x10) | (value & 0x0F);
                break;
        }
        Update();
    }

    private void Update()
    {
        SetCharacter4(0, characters[0]);
        SetCharacter4(1, characters[1]);
    }
}

internal sealed class Vrc6(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly VrcIrq irq = new();
    private readonly byte[] characters = new byte[8];
    private byte bankingMode;
    private bool ramControlled;

    public override bool Interrupt => irq.Interrupt;
    public override bool RamEnabled => !ramControlled || (bankingMode & 0x80) != 0;

    public override void ClockCpu() => irq.Clock();

    public override void Write(ushort address, byte value, long cycle)
    {
        var register = address;
        if (Cartridge.MapperNumber == 26)
        {
            register = (ushort)((address & 0xFFFC) | ((address & 1) << 1) | ((address & 2) >> 1));
        }
        switch (register & 0xF003)
        {
            case >= 0x8000 and <= 0x8003:
                SetProgram16(0, value & 0x0F);
                break;
            case 0xB003:
                bankingMode = value;
                Update();
                break;
            case >= 0xC000 and <= 0xC003:
                SetProgram8(2, value & 0x1F);
                break;
            case >= 0xD000 and <= 0xD003:
                characters[register & 3] = value;
                Update();
                break;
            case >= 0xE000 and <= 0xE003:
                characters[4 + (register & 3)] = value;
                Update();
                break;
            case 0xF000:
                irq.SetReload(value);
                break;
            case 0xF001:
                irq.SetControl(value);
                break;
            case 0xF002:
                irq.Acknowledge();
                break;
        }
    }

    private void Update()
    {
        var paired = (bankingMode & 0x20) != 0;
        var mask = paired switch
        {
            true => 0xFE,
            false => 0xFF
        };
        var odd = paired switch
        {
            true => 1,
            false => 0
        };
        switch (bankingMode & 3)
        {
            case 0:
                for (var slot = 0; slot < 8; slot++)
                {
                    SetCharacter1(slot, characters[slot]);
                }
                break;
            case 1:
                for (var pair = 0; pair < 4; pair++)
                {
                    SetCharacter1(pair * 2, characters[pair] & mask);
                    SetCharacter1(pair * 2 + 1, (characters[pair] & mask) | odd);
                }
                break;
            default:
                for (var slot = 0; slot < 4; slot++)
                {
                    SetCharacter1(slot, characters[slot]);
                }
                for (var pair = 0; pair < 2; pair++)
                {
                    SetCharacter1(4 + pair * 2, characters[4 + pair] & mask);
                    SetCharacter1(5 + pair * 2, (characters[4 + pair] & mask) | odd);
                }
                break;
        }
        UpdateNames();
        ramControlled = true;
    }

    private void UpdateNames()
    {
        switch (bankingMode & 0x2F)
        {
            case 0x20 or 0x27:
                Mirroring = Mirroring.Vertical;
                break;
            case 0x23 or 0x24:
                Mirroring = Mirroring.Horizontal;
                break;
            case 0x28 or 0x2F:
                Mirroring = Mirroring.ScreenLow;
                break;
            case 0x2B or 0x2C:
                Mirroring = Mirroring.ScreenHigh;
                break;
            default:
                SetNamesFromRegisters();
                break;
        }
    }

    private void SetNamesFromRegisters()
    {
        var sixth = characters[6] & 1;
        var seventh = characters[7] & 1;
        switch (bankingMode & 7)
        {
            case 1 or 5:
                SetNamePages(characters[4] & 1, characters[5] & 1, sixth, seventh);
                break;
            case 2 or 3 or 4:
                SetNamePages(sixth, seventh, sixth, seventh);
                break;
            default:
                SetNamePages(sixth, sixth, seventh, seventh);
                break;
        }
    }
}

internal sealed class Vrc7 : BankedMapper
{
    private readonly VrcIrq irq = new();
    private byte control;

    public Vrc7(NromCartridge cartridge) : base(cartridge) => Mirroring = Mirroring.Vertical;

    public override bool Interrupt => irq.Interrupt;
    public override bool RamEnabled => (control & 0x80) != 0;

    public override void ClockCpu() => irq.Clock();

    public override void Write(ushort address, byte value, long cycle)
    {
        var register = (int)address;
        if ((register & 0x10) != 0 && (register & 0xF010) != 0x9010)
        {
            register = (register | 8) & ~0x10;
        }
        switch (register & 0xF038)
        {
            case 0x8000:
                SetProgram8(0, value & 0x3F);
                break;
            case 0x8008:
                SetProgram8(1, value & 0x3F);
                break;
            case 0x9000:
                SetProgram8(2, value & 0x3F);
                break;
            case 0xA000 or 0xA008 or 0xB000 or 0xB008 or 0xC000 or 0xC008 or 0xD000 or 0xD008:
                SetCharacter1((((register >> 12) - 0xA) << 1) | ((register >> 3) & 1), value);
                break;
            case 0xE000:
                control = value;
                Mirroring = (value & 3) switch
                {
                    0 => Mirroring.Vertical,
                    1 => Mirroring.Horizontal,
                    2 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 0xE008:
                irq.SetReload(value);
                break;
            case 0xF000:
                irq.SetControl(value);
                break;
            case 0xF008:
                irq.Acknowledge();
                break;
        }
    }
}
