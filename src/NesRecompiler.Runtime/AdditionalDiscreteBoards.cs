namespace NesRecompiler.Runtime;

internal sealed class DataLatch : BankedMapper
{
    public DataLatch(NromCartridge cartridge) : base(cartridge)
    {
        switch (cartridge.MapperNumber)
        {
            case 13:
                SetProgram32(0);
                Mirroring = Mirroring.Vertical;
                break;
            case 77:
                SetProgram32(0);
                SetNamePages(0, 1, 2, 3);
                break;
            case 180:
                SetProgram16(1, 0);
                break;
            case 190:
                SetProgram16(1, 0);
                Mirroring = Mirroring.Vertical;
                break;
            case 78 or 89:
                break;
            default:
                SetProgram32(0);
                break;
        }
    }

    public override int CharacterOffset(int address)
    {
        if (Cartridge.MapperNumber == 77 && address >= 0x800)
        {
            return Cartridge.CharacterRom.Length + address - 0x800;
        }
        return base.CharacterOffset(address);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Cartridge.MapperNumber is 77 or 78 or 144 or 148)
        {
            var drive = Cartridge.ProgramRom.Span[ProgramOffset(address)];
            value &= drive;
            if (Cartridge.MapperNumber == 144)
            {
                value |= (byte)(drive & 1);
            }
        }
        switch (Cartridge.MapperNumber)
        {
            case 13:
                SetCharacter4(1, value & 3);
                break;
            case 77:
                SetProgram32(value & 15);
                SetCharacter2(0, value >> 4);
                break;
            case 78:
                SetProgram16(0, value & 7);
                SetCharacter8(value >> 4);
                Mirroring = (Cartridge.Submapper, value & 8) switch
                {
                    (3, 0) => Mirroring.Horizontal,
                    (3, _) => Mirroring.Vertical,
                    (_, 0) => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 89:
                SetProgram16(0, (value >> 4) & 7);
                SetCharacter8((value & 7) | ((value >> 4) & 8));
                Mirroring = (value & 8) switch
                {
                    0 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 107:
                SetProgram32(value >> 1);
                SetCharacter8(value);
                break;
            case 144:
                SetProgram32(value & 15);
                SetCharacter8(value >> 4);
                break;
            case 148:
                SetProgram32((value >> 3) & 1);
                SetCharacter8(value & 7);
                break;
            case 149:
                SetCharacter8(value >> 7);
                break;
            case 171 when address >= 0xF000:
                SetCharacter4((address >> 7) & 1, value);
                break;
            case 177:
                SetProgram32(value);
                Mirroring = (value & 32) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 180:
                SetProgram16(1, value & 7);
                break;
            case 190 when (address & 0x2000) == 0:
                SetProgram16(0, (value & 7) | ((address >> 11) & 8));
                break;
            case 190:
                SetCharacter2(address & 3, value);
                break;
        }
    }
}

internal sealed class Pci556 : BankedMapper
{
    public Pci556(NromCartridge cartridge) : base(cartridge) => SetProgram32(0);

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x7000)
        {
            return false;
        }
        SetProgram32(value & 3);
        SetCharacter8((value >> 2) & 3);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class JalecoJf17(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private byte previous;

    public override void Write(ushort address, byte value, long cycle)
    {
        value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        var rising = value & ~previous;
        if ((rising & 0x80) != 0)
        {
            SetProgram16(0, value & 7);
        }
        if ((rising & 0x40) != 0)
        {
            SetCharacter8(value & 15);
        }
        previous = value;
    }
}

internal sealed class OekaKids : BankedMapper
{
    private int outer;
    private int inner;
    private bool inNameTable;

    public OekaKids(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(0);
        SetCharacter4(1, 3);
    }

    public void ReadName(int address)
    {
        if (!inNameTable && address < 0x3000)
        {
            inner = (address >> 8) & 3;
            SetCharacter4(0, outer | inner);
        }
        inNameTable = address < 0x3000;
    }

    public override int CharacterOffset(int address)
    {
        inNameTable = false;
        return base.CharacterOffset(address);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        SetProgram32(value & 3);
        outer = value & 4;
        SetCharacter4(0, outer | inner);
        SetCharacter4(1, outer | 3);
    }
}

internal sealed class Bb : BankedMapper
{
    private int lowBank;
    public override int? LowProgramBank => lowBank;

    public Bb(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram32(-1);
        lowBank = ProgramBankCount8 - 1;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (Cartridge.Submapper)
        {
            case 1 when address < 0xF000:
            case 2 when address < 0xE000:
                return;
            case 4:
                SetCharacter8(value);
                return;
            case 0 when (address & 0x1000) != 0 && address < 0xF000:
                SetCharacter8(value & 1);
                return;
        }
        lowBank = value;
        if (Cartridge.Submapper is 0 or 2)
        {
            SetCharacter8(value);
        }
    }
}

internal sealed class Subor167 : BankedMapper
{
    private readonly byte[] registers = new byte[4];

    public Subor167(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 32);

    public override void Write(ushort address, byte value, long cycle)
    {
        registers[(address >> 13) & 3] = value;
        var bank = (((registers[0] ^ registers[1]) & 16) << 1) | ((registers[2] ^ registers[3]) & 31);
        switch (registers[1] & 12)
        {
            case 0:
                SetProgram16(0, bank);
                SetProgram16(1, 32);
                break;
            case 4:
                SetProgram16(0, 31);
                SetProgram16(1, bank);
                break;
            default:
                SetProgram16(0, bank | 1);
                SetProgram16(1, bank & ~1);
                break;
        }
    }
}

internal sealed class Racermate(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private int counter = 65536;
    private bool interrupt;
    public override bool Interrupt => interrupt;

    public override void ClockCpu()
    {
        if (--counter == 0)
        {
            counter = 1024;
            interrupt = true;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address < 0xC000)
        {
            SetProgram16(0, value >> 6);
            SetCharacter4(1, value & 15);
            return;
        }
        counter = 1024;
        interrupt = false;
    }
}

internal sealed class Mapper170(NromCartridge cartridge) : BankedMapper(cartridge)
{
    private int high;

    public override void SoftReset() => high = 0;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is not (0x6502 or 0x7000))
        {
            return false;
        }
        high = (value << 1) & 128;
        return true;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        0x7001 or 0x7777 => (byte)(high | (address >> 8)),
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class Kaiser7022 : BankedMapper
{
    private int pending;

    public Kaiser7022(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 0);

    public override void SoftReset() => pending = 0;

    public override void BeforeProgramRead(ushort address)
    {
        if (address == 0xFFFC)
        {
            SetProgram16(0, pending);
            SetProgram16(1, pending);
            SetCharacter8(pending);
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address)
        {
            case 0x8000:
                Mirroring = (value & 4) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 0xA000:
                pending = value & 15;
                break;
        }
    }
}

internal sealed class StudyBox : BankedMapper
{
    private readonly byte[] expansion = new byte[3072];
    private int ramBank;
    public override int RamBank => ramBank;

    public StudyBox(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 0);

    public override bool WriteLow(ushort address, byte value)
    {
        switch (address)
        {
            case >= 0x4200 and < 0x4400:
                if ((address & 3) == 0)
                {
                    ramBank = value >> 6;
                }
                else if ((address & 3) == 1)
                {
                    SetProgram16(0, value);
                }
                return true;
            case >= 0x4400 and < 0x5000:
                expansion[address - 0x4400] = value;
                return true;
            default:
                return false;
        }
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        0x4202 => 0x40,
        >= 0x4200 and <= 0x4203 => 0,
        >= 0x4400 and < 0x5000 => expansion[address - 0x4400],
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle) { }
}

internal sealed class BandaiKaraoke : BankedMapper
{
    private bool disconnected;

    public BandaiKaraoke(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 7);

    public override bool MapsProgram(ushort address) => !disconnected || address >= 0xC000;

    public override byte? ReadLow(ushort address, byte openBus) => address switch
    {
        >= 0x6000 => (byte)(openBus & 0xF8),
        _ => null
    };

    public override void Write(ushort address, byte value, long cycle)
    {
        if (MapsProgram(address))
        {
            value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        }
        disconnected = (value & 16) == 0 && ProgramBankCount8 < 32;
        SetProgram16(0, (value & 7) | ((~value >> 1) & 8));
        Mirroring = (value & 32) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
    }
}

internal sealed class NtdecTc112 : BankedMapper
{
    public NtdecTc112(NromCartridge cartridge) : base(cartridge) => SetProgram8(1, -3);

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        switch (address & 3)
        {
            case 0:
                SetCharacter2(0, value >> 1);
                SetCharacter2(1, (value >> 1) + 1);
                break;
            case 1 or 2:
                SetCharacter2((address & 3) + 1, value >> 1);
                break;
            case 3:
                SetProgram8(0, value);
                break;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
