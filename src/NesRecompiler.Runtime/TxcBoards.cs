namespace NesRecompiler.Runtime;

internal sealed class Sachen143(NromCartridge cartridge) : BankedMapper(cartridge)
{
    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x4100 and < 0x6000 => (byte)((~address & 63) | 64),
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class TxcBoard : BankedMapper
{
    private readonly bool jv001;
    private readonly int mask;
    private int accumulator;
    private int stage;
    private int output;
    private bool increase;
    private bool invert;
    private bool y;

    public TxcBoard(NromCartridge cartridge) : base(cartridge)
    {
        jv001 = cartridge.MapperNumber is 147 or 172;
        mask = jv001 switch
        {
            true => 15,
            false => 7
        };
        invert = jv001;
        SetProgram32(0);
    }

    public bool Disconnected => Cartridge.MapperNumber == 173 && CharacterBankCount1 <= 8 && !y;

    private int Inverted(int value) => invert switch
    {
        true => value ^ 255,
        false => value
    };

    public override byte? ReadLow(ushort address, byte openBus)
    {
        if (address >= 0x6000 || (address & 0x103) != 0x100)
        {
            return null;
        }
        var value = (accumulator & mask) | (Inverted(stage) & ~mask);
        return Cartridge.MapperNumber switch
        {
            36 => (byte)((openBus & 0xCF) | ((value << 4) & 0x30)),
            147 => (byte)((value << 2) | (value >> 6)),
            172 => (byte)((openBus & 0xC0) | ReverseSix(value)),
            _ => (byte)((openBus & 0xF0) | (value & 15))
        };
    }

    public void RegisterRead(ushort address)
    {
        if ((address & 0x103) == 0x100)
        {
            y = !invert || (Inverted(stage) & 16) != 0;
            UpdateBanks();
        }
    }

    private int Decode(byte value) => Cartridge.MapperNumber switch
    {
        36 => (value >> 4) & 3,
        147 => (value >> 2) | ((value & 3) << 6),
        172 => ReverseSix(value),
        _ => value & 15
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address >= 0x6000 || (Cartridge.MapperNumber == 36 && address < 0x4100))
        {
            return false;
        }
        if (Cartridge.MapperNumber == 36 && (address & 0xF200) == 0x4200)
        {
            SetCharacter8(value);
        }
        var data = Decode(value);
        switch (address & 0xE103)
        {
            case 0x4100:
                accumulator = increase switch
                {
                    true => (accumulator + 1) & 255,
                    false => Inverted((accumulator & ~mask) | (stage & mask))
                };
                break;
            case 0x4101:
                invert = (data & 1) != 0;
                break;
            case 0x4102:
                stage = data;
                break;
            case 0x4103:
                increase = (data & 1) != 0;
                break;
        }
        y = !invert || (data & 16) != 0;
        if (!jv001)
        {
            UpdateBanks();
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        output = (accumulator & 15) | (jv001 switch
        {
            true => stage & 0xF0,
            false => (stage & 8) << 1
        });
        y = !invert || (Decode(value) & 16) != 0;
        UpdateBanks();
    }

    private void UpdateBanks()
    {
        switch (Cartridge.MapperNumber)
        {
            case 36:
                SetProgram32(output & 3);
                break;
            case 132:
                SetProgram32((output >> 2) & 1);
                SetCharacter8(output & 3);
                break;
            case 147:
                SetProgram32(((output & 32) >> 4) | (output & 1));
                SetCharacter8((output >> 1) & 15);
                break;
            case 172:
                SetCharacter8(output);
                Mirroring = invert switch
                {
                    true => Mirroring.Vertical,
                    false => Mirroring.Horizontal
                };
                break;
            case 173:
                var bank = (output & 1) | ((output & 2) << 1);
                if (y)
                {
                    bank |= 2;
                }
                SetCharacter8(bank);
                break;
        }
    }
}
