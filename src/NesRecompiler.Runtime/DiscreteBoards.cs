namespace NesRecompiler.Runtime;

internal sealed class Mapper241 : BankedMapper
{
    public Mapper241(NromCartridge cartridge) : base(cartridge) => SetProgram32(0);

    public override byte? ReadLow(ushort address) => address switch
    {
        < 0x6000 => 0x50,
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) => SetProgram32(value);
}

internal sealed class Mapper015 : BankedMapper
{
    public Mapper015(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        Mirroring = Mirroring.Vertical;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var bank = value & 0x3F;
        var half = (value >> 7) & 1;
        switch (address & 3)
        {
            case 0:
                SetProgram16(0, bank & ~1);
                SetProgram16(1, bank | 1);
                break;
            case 1:
                SetProgram16(0, bank);
                SetProgram16(1, bank | 7);
                break;
            case 2:
                for (var slot = 0; slot < 4; slot++)
                {
                    SetProgram8(slot, bank * 2 + half);
                }
                break;
            default:
                SetProgram16(0, bank);
                SetProgram16(1, bank);
                break;
        }
        Mirroring = (value & 0x40) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper225 : BankedMapper
{
    private readonly byte[] nibbles = new byte[4];

    public Mapper225(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
        Mirroring = Mirroring.Vertical;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5800 and < 0x6000 => nibbles[address & 3],
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is >= 0x5800 and < 0x6000)
        {
            nibbles[address & 3] = (byte)(value & 0x0F);
            return true;
        }
        return false;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var high = (address >> 8) & 0x40;
        var program = ((address >> 6) & 0x3F) | high;
        if (ProgramBankCount8 == 128 && CharacterBankCount1 == 1024)
        {
            program = ((program >> 1) & 0x30) | (program & 15);
        }
        SetCharacter8((address & 0x3F) | high);
        if ((address & 0x1000) != 0)
        {
            SetProgram16(0, program);
            SetProgram16(1, program);
        }
        else
        {
            SetProgram32(program >> 1);
        }
        Mirroring = (address & 0x2000) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper066 : BankedMapper
{
    public Mapper066(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        SetProgram32((value >> 4) & 3);
        SetCharacter8(value & 3);
    }
}

internal sealed class Mapper079 : BankedMapper
{
    public Mapper079(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if ((address & 0xE100) != 0x4100)
        {
            return false;
        }
        SetProgram32((value >> 3) & 7);
        SetCharacter8((value & 7) | ((value >> 3) & 8));
        if (Cartridge.MapperNumber == 113)
        {
            Mirroring = (value & 0x80) switch
            {
                0 => Mirroring.Horizontal,
                _ => Mirroring.Vertical
            };
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Mapper212 : BankedMapper
{
    public Mapper212(NromCartridge cartridge) : base(cartridge) => Select(0xFFFF);

    public override byte? ReadLow(ushort address) => (address & 0xE010) switch
    {
        0x6000 => 0x80,
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) => Select(address);

    private void Select(int register)
    {
        if ((register & 0x4000) != 0)
        {
            SetProgram32((register >> 1) & 3);
        }
        else
        {
            SetProgram16(0, register & 7);
            SetProgram16(1, register & 7);
        }
        SetCharacter8(register & 7);
        Mirroring = (register & 8) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper203 : BankedMapper
{
    public Mapper203(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override void Write(ushort address, byte value, long cycle)
    {
        SetProgram16(0, value >> 2);
        SetProgram16(1, value >> 2);
        SetCharacter8(value & 3);
    }
}

internal sealed class Mapper070 : BankedMapper
{
    public Mapper070(NromCartridge cartridge) : base(cartridge) => SetCharacter8(0);

    public override void Write(ushort address, byte value, long cycle)
    {
        SetProgram16(0, (value >> 4) & 15);
        SetCharacter8(value & 15);
        if (Cartridge.MapperNumber == 152)
        {
            Mirroring = (value & 0x80) switch
            {
                0 => Mirroring.ScreenLow,
                _ => Mirroring.ScreenHigh
            };
        }
    }
}

internal sealed class Mapper227 : BankedMapper
{
    public Mapper227(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(0, 0);
        SetProgram16(1, 0);
        Mirroring = Mirroring.Vertical;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var pair = (address & 1) != 0;
        var bank = ((address >> 2) & 0x1F) | ((address >> 3) & 0x20);
        var fixedUpper = (address & 0x80) != 0;
        var last = (address & 0x200) != 0;
        var lower = pair switch
        {
            true => bank & ~1,
            false => bank
        };
        var upper = (fixedUpper, pair, last) switch
        {
            (true, true, _) => (bank & ~1) + 1,
            (true, false, _) => bank,
            (false, _, false) => bank & 0x38,
            _ => bank | 7
        };
        SetProgram16(0, lower);
        SetProgram16(1, upper);
        Mirroring = (address & 2) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper058 : BankedMapper
{
    public Mapper058(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override void Write(ushort address, byte value, long cycle)
    {
        var bank = address & 7;
        if ((address & 0x40) != 0)
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        else
        {
            SetProgram32(bank >> 1);
        }
        SetCharacter8((address >> 3) & 7);
        Mirroring = (address & 0x80) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Sachen8259 : BankedMapper
{
    private readonly int[] characters = [0, 0, 0, 0, 0x1C, 0x1D, 0x1E, 0x1F];
    private readonly int shift;
    private int port;
    private bool simple;

    public Sachen8259(NromCartridge cartridge) : base(cartridge)
    {
        shift = cartridge.MapperNumber switch
        {
            141 => 1,
            139 => 2,
            _ => 0
        };
        Mirroring = Mirroring.Vertical;
        SetProgram32(0);
        Apply();
    }

    private bool Separate => Cartridge.MapperNumber == 137;

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address & 0xC101)
        {
            case 0x4100:
                port = value & 7;
                return true;
            case 0x4101:
                Store(value);
                Apply();
                return true;
            default:
                return false;
        }
    }

    private void Store(byte value)
    {
        switch (port)
        {
            case < 4 when Separate:
                characters[port] = (characters[port] & 0x18) | (value & 7);
                break;
            case < 4:
                characters[port] = (characters[port] & 0x38) | (value & 7);
                break;
            case 4 when Separate:
                characters[1] = (characters[1] & 0x0F) | ((value & 1) << 4);
                characters[2] = (characters[2] & 0x0F) | ((value & 2) << 3);
                characters[3] = (characters[3] & 0x0F) | ((value & 4) << 2);
                break;
            case 4:
                for (var slot = 0; slot < 4; slot++)
                {
                    characters[slot] = (characters[slot] & 7) | ((value & 7) << 3);
                }
                break;
            case 5:
                SetProgram32(value & 7);
                break;
            case 6 when Separate:
                characters[3] = (characters[3] & 0x17) | ((value & 1) << 3);
                break;
            case 7:
                simple = (value & 1) != 0;
                SetMirroring(value);
                break;
        }
    }

    private void SetMirroring(byte value)
    {
        if ((value & 1) != 0)
        {
            Mirroring = Mirroring.Vertical;
            return;
        }
        switch (value & 6)
        {
            case 0:
                Mirroring = Mirroring.Vertical;
                break;
            case 2:
                Mirroring = Mirroring.Horizontal;
                break;
            case 4:
                SetNamePages(0, 1, 1, 1);
                break;
            default:
                Mirroring = Mirroring.ScreenLow;
                break;
        }
    }

    private void Apply()
    {
        if (Separate)
        {
            for (var slot = 0; slot < 8; slot++)
            {
                SetCharacter1(slot, characters[slot]);
            }
            return;
        }
        var mask = (1 << shift) - 1;
        for (var slot = 0; slot < 4; slot++)
        {
            var source = simple switch
            {
                true => characters[0],
                false => characters[slot]
            };
            SetCharacter2(slot, (source << shift) | (slot & mask));
        }
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Nanjing : BankedMapper
{
    private readonly byte[] registers = new byte[5];
    private bool toggle = true;
    private bool automatic;
    private int line = 240;

    public Nanjing(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        < 0x5000 or >= 0x6000 => null,
        _ => (address & 0x7700) switch
        {
            0x5100 => (byte)(registers[3] | registers[1] | registers[0] | (registers[2] ^ 0xFF)),
            0x5500 when toggle => (byte)(registers[3] | registers[0]),
            0x5500 => 0,
            _ => 4
        }
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or >= 0x6000)
        {
            return false;
        }
        if (address == 0x5101)
        {
            if (registers[4] != 0 && value == 0)
            {
                toggle = !toggle;
            }
            registers[4] = value;
            return true;
        }
        if (address == 0x5100 && value == 6)
        {
            SetProgram32(3);
            return true;
        }
        switch (address & 0x7300)
        {
            case 0x5000:
                registers[0] = value;
                if ((value & 0x80) == 0 && line < 127)
                {
                    SetCharacter4(0, 0);
                    SetCharacter4(1, 1);
                }
                Update();
                break;
            case 0x5100:
                registers[1] = value;
                if (value == 6)
                {
                    SetProgram32(3);
                }
                break;
            case 0x5200:
                registers[2] = value;
                Update();
                break;
            case 0x5300:
                registers[3] = value;
                break;
        }
        return true;
    }

    private void Update()
    {
        automatic = (registers[0] & 0x80) != 0;
        SetProgram32((registers[0] & 0x0F) | ((registers[2] & 0x0F) << 4));
    }

    public override void LineRendered(int rendered)
    {
        line = rendered;
        if (!automatic)
        {
            return;
        }
        if (rendered == 239)
        {
            SetCharacter4(0, 0);
            SetCharacter4(1, 0);
        }
        else if (rendered == 127)
        {
            SetCharacter4(0, 1);
            SetCharacter4(1, 1);
        }
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
