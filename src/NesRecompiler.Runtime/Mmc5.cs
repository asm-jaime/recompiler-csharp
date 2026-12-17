namespace NesRecompiler.Runtime;

internal sealed class Mmc5(NromCartridge cartridge) : CartridgeMapper(cartridge)
{
    private readonly byte[] programRegisters = [0, 0, 0, 0, 0xFF];
    private readonly int[] characterRegisters = new int[12];
    private readonly byte[] extendedRam = new byte[1024];
    private int programMode = 3;
    private int characterMode;
    private int characterUpper;
    private bool lastBackground;
    private bool firstKey;
    private bool secondKey;
    private int extendedMode;
    private byte nameMapping;
    private byte fillTile;
    private byte fillAttribute;
    private byte factorA;
    private byte factorB;
    private byte target;
    private int counter;
    private bool inFrame;
    private bool enabled;
    private bool pending;

    public override bool Interrupt => enabled && pending;
    public override bool RamWritable => firstKey && secondKey;
    public override int RamBank => programRegisters[0] & 7;
    public bool LargeSprites { get; set; }

    private int ProgramBank(ushort address)
    {
        var slot = (address - 0x8000) >> 13;
        return programMode switch
        {
            0 => 0x80 | (programRegisters[4] & 0x7C) | slot,
            1 when slot >= 2 => 0x80 | (programRegisters[4] & 0x7E) | (slot & 1),
            1 or 2 when slot < 2 => (programRegisters[2] & 0xFE) | slot,
            _ when slot == 3 => 0x80 | programRegisters[4],
            _ => programRegisters[slot + 1]
        };
    }

    public int? HighRamOffset(ushort address)
    {
        var bank = ProgramBank(address);
        if ((bank & 0x80) != 0)
        {
            return null;
        }
        return ((bank & 7) << 13) | (address & 0x1FFF);
    }

    public override int ProgramOffset(ushort address)
    {
        var bank = ProgramBank(address);
        if ((bank & 0x80) == 0)
        {
            throw new NotSupportedException($"Execution outside PRG at CPU ${address:X4}.");
        }
        return (((bank & 0x7F) << 13) | (address & 0x1FFF)) % Cartridge.ProgramRom.Length;
    }

    public override void Write(ushort address, byte value, long cycle) { }

    public override int CharacterOffset(int address) => PatternOffset(address, LargeSprites && lastBackground && !inFrame);

    private int PatternOffset(int address, bool background)
    {
        var size = 8192 >> characterMode;
        var register = (address | (size - 1)) >> 10;
        if (background)
        {
            register = 8 + (register & 3);
        }
        return (characterRegisters[register] * size + (address & (size - 1))) % (CharacterMask + 1);
    }

    public int BackgroundOffset(int address, int location)
    {
        if (extendedMode == 1)
        {
            var bank = (characterUpper << 6) | (extendedRam[location & 0x3FF] & 63);
            return ((bank << 12) | (address & 0xFFF)) % (CharacterMask + 1);
        }
        return PatternOffset(address, LargeSprites);
    }

    public int? BackgroundPalette(int location) => extendedMode switch
    {
        1 => extendedRam[location & 0x3FF] >> 6,
        _ => null
    };

    public override int? NamePage(int quadrant) => (nameMapping >> (2 * quadrant)) & 3;

    public byte ReadName(int index) => index switch
    {
        < 0xC00 when extendedMode <= 1 => extendedRam[index & 0x3FF],
        < 0xC00 => 0,
        < 0xFC0 => fillTile,
        _ => fillAttribute
    };

    public void WriteName(int index, byte value)
    {
        if (index < 0xC00 && extendedMode <= 1)
        {
            extendedRam[index & 0x3FF] = value;
        }
    }

    public void BeginLine(bool rendering)
    {
        if (!rendering)
        {
            inFrame = false;
        }
        else if (!inFrame)
        {
            counter = 0;
            inFrame = true;
        }
        else if (++counter == target)
        {
            pending = true;
        }
    }

    public void ReadNmiVector()
    {
        inFrame = false;
        pending = false;
    }

    public override byte? ReadLow(ushort address)
    {
        switch (address)
        {
            case 0x5204:
                var status = inFrame switch { true => 0x40, false => 0 };
                if (pending)
                {
                    status |= 0x80;
                }
                pending = false;
                return (byte)status;
            case 0x5205:
                return (byte)(factorA * factorB);
            case 0x5206:
                return (byte)((factorA * factorB) >> 8);
            case >= 0x5C00 and < 0x6000 when extendedMode >= 2:
                return extendedRam[address & 0x3FF];
            default:
                return null;
        }
    }

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case 0x5100:
                programMode = value & 3;
                break;
            case 0x5101:
                characterMode = value & 3;
                break;
            case 0x5102:
                firstKey = (value & 3) == 2;
                break;
            case 0x5103:
                secondKey = (value & 3) == 1;
                break;
            case 0x5104:
                extendedMode = value & 3;
                break;
            case 0x5105:
                nameMapping = value;
                break;
            case 0x5106:
                fillTile = value;
                break;
            case 0x5107:
                fillAttribute = (byte)((value & 3) * 0x55);
                break;
            case >= 0x5113 and <= 0x5117:
                programRegisters[address - 0x5113] = value;
                break;
            case >= 0x5120 and <= 0x512B:
                characterRegisters[address - 0x5120] = value | (characterUpper << 8);
                lastBackground = LargeSprites && address >= 0x5128;
                break;
            case 0x5130:
                characterUpper = value & 3;
                break;
            case 0x5203:
                target = value;
                break;
            case 0x5204:
                enabled = (value & 0x80) != 0;
                break;
            case 0x5205:
                factorA = value;
                break;
            case 0x5206:
                factorB = value;
                break;
            case >= 0x5C00 and < 0x6000:
                if (extendedMode != 3)
                {
                    if (extendedMode <= 1 && !inFrame)
                    {
                        value = 0;
                    }
                    extendedRam[address & 0x3FF] = value;
                }
                break;
            default:
                return false;
        }
        return true;
    }
}
