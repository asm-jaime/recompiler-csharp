namespace NesRecompiler.Runtime;

internal sealed class CollectionAddress : BankedMapper
{
    public CollectionAddress(NromCartridge cartridge) : base(cartridge) => Write(0x8000, 0, 0);

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (Cartridge.MapperNumber)
        {
            case 213:
                SetProgram32((address >> 1) & 3);
                SetCharacter8((address >> 3) & 7);
                break;
            case 214:
                Repeat((address >> 2) & 3);
                SetCharacter8(address & 3);
                break;
            case 229:
                if ((address & 30) == 0)
                {
                    SetProgram32(0);
                }
                else
                {
                    Repeat(address & 31);
                }
                SetCharacter8(address & 255);
                Mirroring = (address & 32) switch
                {
                    0 => Mirroring.Vertical,
                    _ => Mirroring.Horizontal
                };
                break;
            case 338:
                Repeat(address & 15);
                SetCharacter8(address & 15);
                Mirroring = (address & 8) switch
                {
                    0 => Mirroring.Horizontal,
                    _ => Mirroring.Vertical
                };
                break;
        }
    }

    private void Repeat(int bank)
    {
        SetProgram16(0, bank);
        SetProgram16(1, bank);
    }
}

internal sealed class Kaiser7057 : BankedMapper
{
    private readonly byte[] pages = new byte[8];

    public Kaiser7057(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram8(1, 13);
        SetProgram16(1, 7);
    }

    public override int? LowProgramOffset(ushort address) => address switch
    {
        >= 0x6000 and < 0x8000 => Offset(address),
        _ => null
    };

    public override int ProgramOffset(ushort address) => address switch
    {
        < 0xA000 => Offset(address),
        _ => base.ProgramOffset(address)
    };

    private int Offset(ushort address)
    {
        var page = pages[(address >> 11) & 7];
        return ((page << 11) | (address & 2047)) % Cartridge.ProgramRom.Length;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address < 0xA000)
        {
            Mirroring = (value & 1) switch
            {
                0 => Mirroring.Horizontal,
                _ => Mirroring.Vertical
            };
        }
        else if (address is >= 0xB000 and < 0xF000)
        {
            var index = ((address >> 12) - 11) * 2 + ((address >> 1) & 1);
            var shift = (address & 1) * 4;
            pages[index] = (byte)((pages[index] & ~(15 << shift)) | ((value & 15) << shift));
        }
    }
}

internal sealed class Mapper230 : BankedMapper
{
    private bool single;

    public Mapper230(NromCartridge cartridge) : base(cartridge) => SoftReset();

    public override void SoftReset()
    {
        single = !single;
        if (single)
        {
            SetProgram16(0, 0);
            SetProgram16(1, 7);
            Mirroring = Mirroring.Vertical;
        }
        else
        {
            SetProgram32(4);
            Mirroring = Mirroring.Horizontal;
        }
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (single)
        {
            SetProgram16(0, value & 7);
            return;
        }
        var bank = (value & 31) + 8;
        if ((value & 32) != 0)
        {
            SetProgram16(0, bank);
            SetProgram16(1, bank);
        }
        else
        {
            SetProgram32(bank >> 1);
        }
        Mirroring = (value & 64) switch
        {
            0 => Mirroring.Horizontal,
            _ => Mirroring.Vertical
        };
    }
}

internal sealed class Waixing242 : BankedMapper
{
    private bool pads;
    public bool CharacterWritable { get; private set; } = true;

    public Waixing242(NromCartridge cartridge) : base(cartridge) => SoftReset();

    public override void SoftReset() => Write(0x8000, 0, 0);

    public override int ProgramOffset(ushort address)
    {
        if (pads)
        {
            address &= 0xFFE0;
        }
        return base.ProgramOffset(address);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        Mirroring = (address & 2) switch
        {
            0 => Mirroring.Vertical,
            _ => Mirroring.Horizontal
        };
        if (Cartridge.BatteryBacked)
        {
            SetProgram32((address >> 3) & 15);
            return;
        }
        pads = (address & 256) != 0;
        CharacterWritable = (address & 128) == 0;
        var bank = (address >> 2) & 31;
        if (ProgramBankCount8 == 80 && (address & 1024) == 0)
        {
            bank = 32 | (bank & 7);
        }
        var lower = bank & ~(address & 1);
        var upper = (address & 0x280) switch
        {
            0 => bank & ~7,
            0x200 => bank | 7,
            _ => bank | (address & 1)
        };
        SetProgram16(0, lower);
        SetProgram16(1, upper);
    }
}

internal sealed class Mapper244 : BankedMapper
{
    public Mapper244(NromCartridge cartridge) : base(cartridge) => SetProgram32(0);

    public override void Write(ushort address, byte value, long cycle)
    {
        if ((value & 8) == 0)
        {
            ReadOnlySpan<byte> programs = [0, 1, 2, 3, 3, 2, 1, 0, 0, 2, 1, 3, 3, 1, 2, 0];
            SetProgram32(programs[((value >> 2) & 12) | (value & 3)]);
            return;
        }
        ReadOnlySpan<byte> characters =
        [
            0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7,
            0, 1, 4, 5, 2, 3, 6, 7, 0, 4, 1, 5, 2, 6, 3, 7,
            0, 4, 2, 6, 1, 5, 3, 7, 0, 2, 4, 6, 1, 3, 5, 7,
            7, 6, 5, 4, 3, 2, 1, 0, 7, 6, 5, 4, 3, 2, 1, 0
        ];
        SetCharacter8(characters[((value >> 1) & 56) | (value & 7)]);
    }
}

internal sealed class Mapper246(NromCartridge cartridge) : BankedMapper(cartridge)
{
    public override void SoftReset() => SetProgram8(3, -1);

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x6000 or >= 0x6800)
        {
            return false;
        }
        if ((address & 4) == 0)
        {
            SetProgram8(address & 3, value);
        }
        else
        {
            SetCharacter2(address & 3, value);
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
