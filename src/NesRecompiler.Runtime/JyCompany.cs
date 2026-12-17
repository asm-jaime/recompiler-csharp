namespace NesRecompiler.Runtime;

internal sealed class JyCompany : QuadrantMapper
{
    private readonly int[] programs = new int[4];
    private readonly int[] lowCharacters = new int[8];
    private readonly int[] highCharacters = new int[8];
    private readonly int[] latches = [0, 4];
    private readonly int[] names = new int[4];
    private int programMode;
    private bool programAtLow;
    private int lowBank;
    private int characterMode;
    private bool blockMode;
    private int block;
    private int group;

    public override int ProgramOffset(ushort address)
    {
        var offset = base.ProgramOffset(address);
        if (Cartridge.MapperNumber == 281)
        {
            return ((group << 18) | (offset & 0x3FFFF)) % Cartridge.ProgramRom.Length;
        }
        return offset;
    }

    public override int CharacterOffset(int address)
    {
        var offset = base.CharacterOffset(address);
        if (Cartridge.MapperNumber == 281)
        {
            return ((group << 18) | (offset & 0x3FFFF)) % (CharacterBankCount1 * 1024);
        }
        return offset;
    }

    private bool mirrorCharacters;
    private int mirroring;
    private bool advancedNames;
    private bool enabled;
    private int source;
    private int direction;
    private bool smallPrescaler;
    private int prescaler;
    private int counter;
    private int xorValue;
    private bool interrupt;
    private bool a12;
    private int multiplicand;
    private int multiplier;
    private byte scratch;

    public JyCompany(NromCartridge cartridge) : base(cartridge) => Update();

    public override bool Interrupt => interrupt;
    public override bool RamEnabled => false;
    public override int? LowProgramBank => programAtLow switch
    {
        true when Cartridge.MapperNumber == 281 => ((group << 5) | (lowBank & 31)) % ProgramBankCount8,
        true => lowBank % ProgramBankCount8,
        false => null
    };

    private bool AdvancedNames => Cartridge.MapperNumber switch
    {
        90 => false,
        211 => true,
        _ => advancedNames
    };

    public override void ClockCpu()
    {
        if (source == 0)
        {
            Tick();
        }
    }

    public override void DriveA12(bool high)
    {
        if (source == 1 && high && !a12)
        {
            Tick();
        }
        a12 = high;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        < 0x5000 => null,
        < 0x6000 => (address & 0xF803) switch
        {
            0x5000 => 0,
            0x5800 => (byte)(multiplicand * multiplier),
            0x5801 => (byte)((multiplicand * multiplier) >> 8),
            0x5803 => scratch,
            _ => (byte)(address >> 8)
        },
        _ => (byte)(address >> 8)
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x5000)
        {
            return false;
        }
        switch (address & 0xF803)
        {
            case 0x5800:
                multiplicand = value;
                break;
            case 0x5801:
                multiplier = value;
                break;
            case 0x5803:
                scratch = value;
                break;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var register = address & 0xF007;
        switch (register)
        {
            case < 0x9000:
                programs[register & 3] = value & 0x7F;
                break;
            case < 0xA000:
                lowCharacters[register & 7] = value;
                break;
            case < 0xB000:
                highCharacters[register & 7] = value;
                break;
            case < 0xB004:
                names[register & 3] = value;
                break;
            case < 0xC000:
                break;
            case < 0xD000:
                WriteInterrupt(register, value);
                break;
            case 0xD000:
                programMode = value & 7;
                characterMode = (value >> 3) & 3;
                advancedNames = (value & 0x20) != 0;
                programAtLow = (value & 0x80) != 0;
                break;
            case 0xD001:
                mirroring = value & 3;
                break;
            case 0xD003 when Cartridge.MapperNumber == 281:
                group = value & 3;
                break;
            case 0xD003:
                mirrorCharacters = (value & 0x80) != 0;
                blockMode = (value & 0x20) == 0;
                block = ((value & 0x18) >> 2) | (value & 1);
                break;
        }
        Update();
    }

    private void WriteInterrupt(int register, byte value)
    {
        switch (register)
        {
            case 0xC000:
                enabled = (value & 1) != 0;
                interrupt &= enabled;
                break;
            case 0xC001:
                direction = (value >> 6) & 3;
                smallPrescaler = (value & 4) != 0;
                source = value & 3;
                break;
            case 0xC002:
                enabled = false;
                interrupt = false;
                break;
            case 0xC003:
                enabled = true;
                break;
            case 0xC004:
                prescaler = value ^ xorValue;
                break;
            case 0xC005:
                counter = value ^ xorValue;
                break;
            case 0xC006:
                xorValue = value;
                break;
        }
    }

    private void Tick()
    {
        var limit = smallPrescaler switch
        {
            true => 7,
            false => 0xFF
        };
        var scaled = prescaler & limit;
        var clock = false;
        switch (direction)
        {
            case 1:
                scaled++;
                clock = (scaled & limit) == 0;
                break;
            case 2:
                scaled = (scaled - 1) & 0xFF;
                clock = scaled == 0;
                break;
        }
        prescaler = (prescaler & ~limit) | (scaled & limit);
        if (!clock)
        {
            return;
        }
        if (direction == 1)
        {
            counter = (counter + 1) & 0xFF;
            interrupt |= counter == 0 && enabled;
        }
        else
        {
            counter = (counter - 1) & 0xFF;
            interrupt |= counter == 0xFF && enabled;
        }
    }

    private void Update()
    {
        UpdateProgram();
        UpdateCharacters();
        UpdateNames();
    }

    private void UpdateProgram()
    {
        var invert = (programMode & 3) == 3;
        var banks = new int[4];
        for (var index = 0; index < 4; index++)
        {
            banks[index] = Invert(programs[index], invert);
        }
        var last = (programMode & 4) != 0;
        switch (programMode & 3)
        {
            case 0:
                var whole = Choose(last, banks[3], 0x3C);
                for (var slot = 0; slot < 4; slot++)
                {
                    SetProgram8(slot, whole + slot);
                }
                lowBank = banks[3] * 4 + 3;
                break;
            case 1:
                var upper = Choose(last, banks[3], 0x3E);
                SetProgram16(0, banks[1]);
                SetProgram8(2, upper);
                SetProgram8(3, upper + 1);
                lowBank = banks[3] * 2 + 1;
                break;
            default:
                SetProgram8(0, banks[0]);
                SetProgram8(1, banks[1]);
                SetProgram8(2, banks[2]);
                SetProgram8(3, Choose(last, banks[3], 0x3F));
                lowBank = banks[3];
                break;
        }
    }

    private int Choose(bool selected, int bank, int fallback) => selected switch
    {
        true => bank,
        false => fallback
    };

    private int Invert(int bank, bool invert) => invert switch
    {
        true => ((bank & 1) << 6) | ((bank & 2) << 4) | ((bank & 4) << 2) | ((bank & 0x10) >> 2) |
            ((bank & 0x20) >> 4) | ((bank & 0x40) >> 6),
        false => bank
    };

    private int Character(int index)
    {
        if (characterMode >= 2 && mirrorCharacters && index is 2 or 3)
        {
            index -= 2;
        }
        if (!blockMode)
        {
            return lowCharacters[index] | (highCharacters[index] << 8);
        }
        var shift = 5 + characterMode;
        return (lowCharacters[index] & ((1 << shift) - 1)) | (block << shift);
    }

    private void UpdateCharacters()
    {
        switch (characterMode)
        {
            case 0:
                SetCharacter8(Character(0));
                break;
            case 1:
                SetCharacter4(0, Character(latches[0]));
                SetCharacter4(1, Character(latches[1]));
                break;
            case 2:
                for (var slot = 0; slot < 4; slot++)
                {
                    SetCharacter2(slot, Character(slot * 2));
                }
                break;
            default:
                for (var slot = 0; slot < 8; slot++)
                {
                    SetCharacter1(slot, Character(slot));
                }
                break;
        }
    }

    private void UpdateNames()
    {
        if (AdvancedNames)
        {
            for (var quadrant = 0; quadrant < 4; quadrant++)
            {
                SetNamePage(quadrant, names[quadrant] & 1);
            }
            return;
        }
        Mirroring = mirroring switch
        {
            0 => Mirroring.Vertical,
            1 => Mirroring.Horizontal,
            2 => Mirroring.ScreenLow,
            _ => Mirroring.ScreenHigh
        };
    }
}
