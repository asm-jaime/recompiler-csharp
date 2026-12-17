namespace NesRecompiler.Runtime;

internal sealed class TaitoTc0190(NromCartridge cartridge) : BankedMapper(cartridge)
{
    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xA003)
        {
            case 0x8000:
                SetProgram8(0, value & 0x3F);
                Mirroring = (value & 0x40) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0x8001:
                SetProgram8(1, value & 0x3F);
                break;
            case 0x8002:
                SetCharacter2(0, value);
                break;
            case 0x8003:
                SetCharacter2(1, value);
                break;
            default:
                SetCharacter1(4 + (address & 3), value);
                break;
        }
    }
}

internal sealed class TaitoTc0690(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly int[] programs = [0, 1];
    private readonly int[] characters = [0, 1, 2, 3, 4, 5, 6, 7];
    private bool? vertical;
    private bool enabled;
    private bool asserted;
    private int delay;

    public override bool Interrupt => asserted;
    public override bool Vertical => vertical ?? Cartridge.VerticalMirroring;

    public override int ProgramOffset(ushort address)
    {
        var count = Math.Max(1, Cartridge.ProgramRom.Length / 8192);
        var bank = ((address >> 13) & 3) switch
        {
            0 => programs[0],
            1 => programs[1],
            2 => count - 2,
            _ => count - 1
        };
        return (Wrap(bank, count) << 13) | (address & 0x1FFF);
    }

    public override int CharacterOffset(int address)
    {
        var count = (CharacterMask + 1) / 1024;
        return (Wrap(characters[(address >> 10) & 7], count) << 10) | (address & 0x3FF);
    }

    private int Wrap(int bank, int count) => ((bank % count) + count) % count;

    public override void ClockCpu()
    {
        base.ClockCpu();
        if (delay == 0 && !asserted && base.Interrupt)
        {
            delay = Cartridge.Submapper switch
            {
                1 => 6,
                _ => 22
            };
        }
        if (delay > 0)
        {
            delay--;
            asserted |= delay == 0;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE003)
        {
            case 0x8000 or 0x8001:
                programs[address & 1] = value & 0x3F;
                break;
            case 0x8002 or 0x8003:
                characters[(address & 1) * 2] = value * 2;
                characters[(address & 1) * 2 + 1] = value * 2 + 1;
                break;
            case 0xA000 or 0xA001 or 0xA002 or 0xA003:
                characters[4 + (address & 3)] = value;
                break;
            case 0xC000:
                Acknowledge(cycle);
                var bias = Cartridge.Submapper switch
                {
                    1 => 1,
                    _ => 0
                };
                base.Write(0xC000, (byte)((value ^ 0xFF) + bias), cycle);
                break;
            case 0xC001:
                Acknowledge(cycle);
                base.Write(0xC001, 0, cycle);
                break;
            case 0xC002:
                enabled = true;
                base.Write(0xE001, 0, cycle);
                break;
            case 0xC003:
                enabled = false;
                Acknowledge(cycle);
                break;
            case 0xE000:
                vertical = (value & 0x40) == 0;
                break;
        }
    }

    private void Acknowledge(long cycle)
    {
        base.Write(0xE000, 0, cycle);
        if (enabled)
        {
            base.Write(0xE001, 0, cycle);
        }
        asserted = false;
        delay = 0;
    }
}

internal sealed class TaitoX1005(NromCartridge cartridge) : QuadrantMapper(cartridge)
{
    private byte permission;

    private bool Alternate => Cartridge.MapperNumber == 207;

    public override byte? ReadLow(ushort address) => address switch
    {
        < 0x6000 => null,
        >= 0x7F00 when permission == 0xA3 => null,
        _ => (byte)(address >> 8)
    };

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case < 0x6000:
                return false;
            case >= 0x7EF0 and <= 0x7EFF:
                WriteRegister(address, value);
                return true;
            case >= 0x7F00:
                return permission != 0xA3;
            default:
                return true;
        }
    }

    private void WriteRegister(ushort address, byte value)
    {
        switch (address)
        {
            case 0x7EF0 or 0x7EF1:
                var pair = address & 1;
                SetCharacter1(pair * 2, value);
                SetCharacter1(pair * 2 + 1, value + 1);
                if (Alternate)
                {
                    SetNamePage(pair * 2, value >> 7);
                    SetNamePage(pair * 2 + 1, value >> 7);
                }
                break;
            case <= 0x7EF5:
                SetCharacter1(address - 0x7EF0 + 2, value);
                break;
            case <= 0x7EF7 when !Alternate:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Horizontal,
                    _ => Mirroring.Vertical
                };
                break;
            case <= 0x7EF7:
                break;
            case <= 0x7EF9:
                permission = value;
                break;
            case <= 0x7EFB:
                SetProgram8(0, value);
                break;
            case <= 0x7EFD:
                SetProgram8(1, value);
                break;
            default:
                SetProgram8(2, value);
                break;
        }
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class TaitoX1017(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private readonly byte[] characters = new byte[6];
    private readonly byte[] permissions = new byte[3];
    private int characterMode;

    public override byte? ReadLow(ushort address) => address switch
    {
        < 0x6000 => null,
        _ when Accessible(address) => null,
        _ => (byte)(address >> 8)
    };

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case < 0x6000:
                return false;
            case >= 0x7EF0 and <= 0x7EFF:
                WriteRegister(address, value);
                return true;
            default:
                return !Accessible(address);
        }
    }

    private bool Accessible(ushort address) => address switch
    {
        < 0x6800 => permissions[0] == 0xCA,
        < 0x7000 => permissions[1] == 0x69,
        < 0x7400 => permissions[2] == 0x84,
        _ => false
    };

    private void WriteRegister(ushort address, byte value)
    {
        switch (address)
        {
            case <= 0x7EF5:
                characters[address & 0x0F] = value;
                UpdateCharacters();
                break;
            case 0x7EF6:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Horizontal,
                    _ => Mirroring.Vertical
                };
                characterMode = (value >> 1) & 1;
                UpdateCharacters();
                break;
            case <= 0x7EF9:
                permissions[(address & 0x0F) - 7] = value;
                break;
            case <= 0x7EFC:
                SetProgram8(address - 0x7EFA, value >> 2);
                break;
        }
    }

    private void UpdateCharacters()
    {
        var pairs = characterMode * 2;
        var singles = 4 - characterMode * 4;
        SetCharacter2(pairs, characters[0] >> 1);
        SetCharacter2(pairs + 1, characters[1] >> 1);
        for (var slot = 0; slot < 4; slot++)
        {
            SetCharacter1(singles + slot, characters[2 + slot]);
        }
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
