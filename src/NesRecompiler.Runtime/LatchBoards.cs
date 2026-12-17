namespace NesRecompiler.Runtime;

internal sealed class JalecoLatch : BankedMapper
{
    public JalecoLatch(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        switch (Cartridge.MapperNumber)
        {
            case 87:
                SetCharacter8(((value & 1) << 1) | ((value & 2) >> 1));
                break;
            case 140:
                SetProgram32((value >> 4) & 3);
                SetCharacter8(value & 0x0F);
                break;
            default:
                SetCharacter4(0, value & 7);
                SetCharacter4(1, 0x80 | ((value >> 4) & 7));
                break;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class AddressLatch : BankedMapper
{
    public AddressLatch(NromCartridge cartridge) : base(cartridge)
    {
        SetCharacter8(0);
        switch (cartridge.MapperNumber)
        {
            case 61 or 62 or 201:
                SetProgram32(0);
                break;
            case 200 or 228 or 204:
                Write(0x8000, 0, 0);
                break;
            default:
                SetProgram16(0, 0);
                SetProgram16(1, 0);
                break;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (Cartridge.MapperNumber)
        {
            case 228:
                Select228(address, value);
                break;
            case 204:
                Select204(address);
                break;
            case 200:
                var line = Cartridge.Submapper switch { 1 => 4, _ => 8 };
                var page = address & (line * 2 - 1);
                Pair(page, true);
                SetCharacter8(page);
                Mirror((address & line) != 0);
                break;
            case 201:
                SetProgram32(address & 3);
                SetCharacter8(address & 7);
                break;
            case 61:
                Pair(((address & 0x0F) << 1) | ((address >> 5) & 1), (address & 0x10) != 0);
                Mirror((address & 0x80) != 0);
                break;
            case 62:
                Pair(((address & 0x3F00) >> 8) | (address & 0x40), (address & 0x20) != 0);
                SetCharacter8(((address & 0x1F) << 2) | (value & 3));
                Mirror((address & 0x80) != 0);
                break;
            case 202:
                Select202(address);
                break;
            case 231:
                var bank = ((address >> 5) & 1) | (address & 0x1E);
                SetProgram16(0, bank & 0x1E);
                SetProgram16(1, bank);
                Mirror((address & 0x80) != 0);
                break;
        }
    }

    private void Pair(int bank, bool single)
    {
        if (single)
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        else
        {
            SetProgram16(0, bank & ~1);
            SetProgram16(1, (bank & ~1) + 1);
        }
    }

    private void Mirror(bool horizontal)
    {
        Mirroring = horizontal switch
        {
            true => Mirroring.Horizontal,
            false => Mirroring.Vertical
        };
    }

    private void Select228(ushort address, byte value)
    {
        var chip = (address >> 11) & 3;
        if (chip == 3)
        {
            chip = 2;
        }
        Pair(((address >> 6) & 0x1F) | (chip << 5), (address & 0x20) != 0);
        SetCharacter8(((address & 0x0F) << 2) | (value & 3));
        Mirror((address & 0x2000) != 0);
    }

    private void Select204(ushort address)
    {
        var mask = address & 6;
        var low = mask switch
        {
            6 => 6,
            _ => mask + (address & 1)
        };
        var high = mask switch
        {
            6 => 7,
            _ => mask + (address & 1)
        };
        SetProgram16(0, low);
        SetProgram16(1, high);
        SetCharacter8(low);
        Mirror((address & 0x10) != 0);
    }

    private void Select202(ushort address)
    {
        var bank = (address >> 1) & 7;
        SetCharacter8(bank);
        SetProgram16(0, bank);
        var upper = (address & 9) switch
        {
            9 => bank + 1,
            _ => bank
        };
        SetProgram16(1, upper);
        Mirror((address & 1) != 0);
    }
}

internal sealed class Mapper057 : BankedMapper
{
    private readonly byte[] registers = new byte[2];

    public Mapper057(NromCartridge cartridge) : base(cartridge) => Update();

    public override void Write(ushort address, byte value, long cycle)
    {
        registers[(address & 0x0800) >> 11] = value;
        Update();
    }

    private void Update()
    {
        Mirroring = (registers[1] & 8) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
        SetCharacter8(((registers[0] & 0x40) >> 3) | ((registers[0] | registers[1]) & 7));
        var bank = (registers[1] >> 5) & 7;
        if ((registers[1] & 0x10) != 0)
        {
            SetProgram16(0, bank & 6);
            SetProgram16(1, (bank & 6) + 1);
        }
        else
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
    }
}

internal sealed class Mapper226 : BankedMapper
{
    private readonly byte[] registers = new byte[2];

    private int resetBit;

    public override void SoftReset()
    {
        Array.Clear(registers);
        if (Cartridge.MapperNumber == 233)
        {
            resetBit ^= 32;
        }
        SetProgram32(resetBit >> 1);
    }

    public Mapper226(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        registers[address & 1] = value;
        var group = Cartridge.MapperNumber switch
        {
            233 => resetBit,
            _ => (registers[0] & 0x80) >> 2
        };
        var bank = (registers[0] & 0x1F) | group | ((registers[1] & 1) << 6);
        if (Cartridge.MapperNumber == 226 && Cartridge.ProgramRom.Length == 3 * 512 * 1024 && bank >= 64)
        {
            bank -= 32;
        }
        if ((registers[0] & 0x20) != 0)
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        else
        {
            SetProgram16(0, bank & 0xFE);
            SetProgram16(1, (bank & 0xFE) + 1);
        }
        Mirroring = (registers[0] & 0x40) switch
        {
            0 => Mirroring.Horizontal,
            _ => Mirroring.Vertical
        };
    }
}

internal sealed class Mapper232 : BankedMapper
{
    private int block;
    private int page;

    public Mapper232(NromCartridge cartridge) : base(cartridge) => Update();

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address >= 0xC000)
        {
            page = value & 3;
        }
        else if (Cartridge.Submapper == 1)
        {
            block = ((value >> 4) & 1) | ((value >> 2) & 2);
        }
        else
        {
            block = (value >> 3) & 3;
        }
        Update();
    }

    private void Update()
    {
        SetProgram16(0, (block << 2) | page);
        SetProgram16(1, (block << 2) | 3);
    }
}

internal sealed class Mapper034 : BankedMapper
{
    public Mapper034(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    private bool Nina => Cartridge.Submapper switch
    {
        1 => true,
        2 => false,
        _ => !Cartridge.CharacterRom.IsEmpty
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (!Nina || address < 0x7FFD)
        {
            return false;
        }
        switch (address)
        {
            case 0x7FFD:
                SetProgram32(value & 1);
                break;
            case 0x7FFE:
                SetCharacter4(0, value & 0x0F);
                break;
            default:
                SetCharacter4(1, value & 0x0F);
                break;
        }
        return false;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (!Nina)
        {
            SetProgram32(value);
        }
    }
}

internal sealed class Sachen133 : BankedMapper
{
    public Sachen133(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if ((address & 0x6100) != 0x4100)
        {
            return false;
        }
        SetProgram32((value >> 2) & 1);
        SetCharacter8(value & 3);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Sachen150 : BankedMapper
{
    private readonly byte[] registers = new byte[8];
    private int selected;

    public Sachen150(NromCartridge cartridge) : base(cartridge) => Update();

    public override byte? ReadLow(ushort address) => (address & 0xC101) switch
    {
        0x4101 => (byte)(registers[selected] & 7),
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address & 0xC101)
        {
            case 0x4100:
                selected = value & 7;
                return true;
            case 0x4101:
                registers[selected] = (byte)(value & 7);
                Update();
                return true;
            default:
                return false;
        }
    }

    private void Update()
    {
        var character = Cartridge.MapperNumber switch
        {
            150 => ((registers[4] & 1) << 2) | (registers[6] & 3),
            _ => (registers[2] & 1) | ((registers[4] & 1) << 1) | ((registers[6] & 3) << 2)
        };
        SetCharacter8(character);
        SetProgram32(registers[5] & 3);
        switch ((registers[7] >> 1) & 3)
        {
            case 0:
                SetNamePages(0, 0, 0, 1);
                break;
            case 1:
                Mirroring = Mirroring.Horizontal;
                break;
            case 2:
                Mirroring = Mirroring.Vertical;
                break;
            default:
                Mirroring = Mirroring.ScreenLow;
                break;
        }
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Caltron41 : BankedMapper
{
    private int program;
    private int character;

    public Caltron41(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x6000 or > 0x67FF)
        {
            return false;
        }
        program = address & 7;
        character = (character & 3) | ((address >> 1) & 0x0C);
        SetProgram32(program);
        SetCharacter8(character);
        Mirroring = (address & 0x20) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (program >= 4)
        {
            character = (character & 0x0C) | (value & 3);
            SetCharacter8(character);
        }
    }
}

internal sealed class Mapper240 : BankedMapper
{
    public Mapper240(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter8(0);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address >= 0x6000)
        {
            return false;
        }
        SetProgram32((value >> 4) & 0x0F);
        SetCharacter8(value & 0x0F);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class ColorDreams46 : BankedMapper
{
    private readonly byte[] registers = new byte[2];

    public ColorDreams46(NromCartridge cartridge) : base(cartridge) => Update();

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        registers[0] = value;
        Update();
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        registers[1] = value;
        Update();
    }

    private void Update()
    {
        SetProgram32(((registers[0] & 0x0F) << 1) | (registers[1] & 1));
        SetCharacter8(((registers[0] & 0xF0) >> 1) | ((registers[1] & 0x70) >> 4));
    }
}

internal sealed class Sunsoft93 : BankedMapper
{
    public Sunsoft93(NromCartridge cartridge) : base(cartridge) => SetCharacter8(0);

    public override void Write(ushort address, byte value, long cycle) => SetProgram16(0, (value >> 4) & 7);
}

internal sealed class Waixing178 : BankedMapper
{
    private readonly byte[] registers = new byte[4];

    public Waixing178(NromCartridge cartridge) : base(cartridge)
    {
        SetCharacter8(0);
        Update();
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x4800 or > 0x4FFF)
        {
            return false;
        }
        registers[address & 3] = value;
        Update();
        return true;
    }

    private void Update()
    {
        var bank = (registers[2] << 3) | (registers[1] & 7);
        switch (registers[0] & 6)
        {
            case 2:
                SetProgram16(0, bank);
                SetProgram16(1, (registers[2] << 3) | 7);
                break;
            case 6:
                SetProgram16(0, bank);
                SetProgram16(1, (registers[2] << 3) | 6 | (registers[1] & 1));
                break;
            case 4:
                SetProgram16(0, bank);
                SetProgram16(1, bank);
                break;
            default:
                SetProgram16(0, bank);
                SetProgram16(1, bank + 1);
                break;
        }
        Mirroring = (registers[0] & 1) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Mapper112 : BankedMapper
{
    private readonly byte[] registers = new byte[8];
    private int current;
    private int outer;

    public Mapper112(NromCartridge cartridge) : base(cartridge)
    {
        Mirroring = Mirroring.Vertical;
        Update();
    }

    public override bool WriteLow(ushort address, byte value) => address < 0x6000;

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE001)
        {
            case 0x8000:
                current = value & 7;
                break;
            case 0xA000:
                registers[current] = value;
                break;
            case 0xC000:
                outer = value;
                break;
            case 0xE000:
                Mirroring = (value & 1) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
        }
        Update();
    }

    private void Update()
    {
        SetProgram8(0, registers[0]);
        SetProgram8(1, registers[1]);
        SetCharacter1(0, registers[2]);
        SetCharacter1(1, registers[2] + 1);
        SetCharacter1(2, registers[3]);
        SetCharacter1(3, registers[3] + 1);
        for (var slot = 4; slot < 8; slot++)
        {
            SetCharacter1(slot, registers[slot] | (((outer >> slot) & 1) << 8));
        }
    }
}

internal sealed class Mapper221 : BankedMapper
{
    private int mode;
    private int program;

    public Mapper221(NromCartridge cartridge) : base(cartridge)
    {
        SetCharacter8(0);
        Update();
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if ((address & 0xC000) == 0x8000)
        {
            mode = address;
        }
        else
        {
            program = address & 7;
        }
        Update();
    }

    private void Update()
    {
        var outer = (mode & 0xFC) >> 2;
        if ((mode & 2) == 0)
        {
            SetProgram16(0, outer | program);
            SetProgram16(1, outer | program);
        }
        else if ((mode & 0x100) != 0)
        {
            SetProgram16(0, outer | program);
            SetProgram16(1, outer | 7);
        }
        else
        {
            SetProgram16(0, outer | (program & 6));
            SetProgram16(1, (outer | (program & 6)) + 1);
        }
        Mirroring = (mode & 1) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper234 : BankedMapper
{
    private readonly byte[] registers = new byte[2];

    public Mapper234(NromCartridge cartridge) : base(cartridge)
    {
        if (cartridge.ProgramRom.Length is 32768 or 65536)
        {
            registers[0] = cartridge.ProgramRom.Length switch { 32768 => 1, _ => 0x42 };
            if (!cartridge.VerticalMirroring)
            {
                registers[0] |= 0x80;
            }
        }
        Update();
    }

    public override void ProgramRead(ushort address, byte value)
    {
        if (address is >= 0xFF80 and <= 0xFF9F or >= 0xFFE8 and <= 0xFFF7)
        {
            Latch(address, value);
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        Latch(address, (byte)(value & Cartridge.ProgramRom.Span[ProgramOffset(address)]));
    }

    private void Latch(ushort address, byte value)
    {
        if (address is >= 0xFF80 and <= 0xFF9F)
        {
            if ((registers[0] & 0x3F) == 0)
            {
                registers[0] = value;
            }
        }
        else if (address is >= 0xFFE8 and <= 0xFFF7)
        {
            registers[1] = (byte)(value & 0x71);
        }
        Update();
    }

    private void Update()
    {
        if ((registers[0] & 0x40) != 0)
        {
            SetProgram32((registers[0] & 0x0E) | (registers[1] & 1));
            SetCharacter8(((registers[0] << 2) & 0x38) | ((registers[1] >> 4) & 7));
        }
        else
        {
            SetProgram32(registers[0] & 0x0F);
            SetCharacter8(((registers[0] << 2) & 0x3C) | ((registers[1] >> 4) & 3));
        }
        Mirroring = (registers[0] & 0x80) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class Mapper216 : BankedMapper
{
    public Mapper216(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override byte? ReadLow(ushort address) => address switch
    {
        0x5000 => 0,
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle)
    {
        SetProgram32(address & 1);
        SetCharacter8((address & 0x0E) >> 1);
    }
}

internal sealed class Mapper060 : BankedMapper
{
    private int slot;

    public override void SoftReset()
    {
        slot = (slot + 1) % Math.Max(1, ProgramBankCount8 / 2);
        SetProgram16(0, slot);
        SetProgram16(1, slot);
        SetCharacter8(slot);
    }

    public Mapper060(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(0, 0);
        SetProgram16(1, 0);
        SetCharacter8(0);
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
