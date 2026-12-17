namespace NesRecompiler.Runtime;

internal sealed class HpMulticart(NromCartridge cartridge) : Mmc3(cartridge)
{
    private readonly byte[] registers = new byte[4];
    private bool locked;
    private int latch;
    private bool Discrete => (registers[0] & 4) != 0;

    public override bool Vertical => Discrete switch
    {
        true => (latch & 4) != 0,
        false => base.Vertical
    };

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x5000 and < 0x6000 => 0,
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x5000 or >= 0x6000)
        {
            return false;
        }
        if (!locked)
        {
            registers[address & 3] = value;
            locked = (value & 128) != 0;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Discrete)
        {
            latch = value;
        }
        else
        {
            base.Write(address, value, cycle);
        }
    }

    protected override int OuterProgram(int bank, ushort address)
    {
        var outer = registers[1];
        if (Discrete)
        {
            if ((registers[0] & 15) == 4)
            {
                return ((outer & 31) << 1) | ((address >> 13) & 1);
            }
            return ((outer & 30) << 1) | ((address >> 13) & 3);
        }
        return (registers[0] & 2) switch
        {
            0 => (bank & 31) | ((outer & 16) << 1),
            _ => (bank & 15) | ((outer & 24) << 1)
        };
    }

    public override int CharacterOffset(int address)
    {
        if (!Discrete)
        {
            return base.CharacterOffset(address);
        }
        var mask = (registers[0] & 3) switch { 2 => 1, 3 => 3, _ => 0 };
        var page = (registers[2] & 63 & ~mask) | (latch & mask);
        return ((page << 13) | address) & CharacterMask;
    }

    protected override int OuterCharacter(int bank) => (registers[0] & 1) switch
    {
        0 => (bank & 255) | ((registers[2] & 32) << 3),
        _ => (bank & 127) | ((registers[2] & 48) << 3)
    };
}

internal sealed class Bmc287(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int selection;

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000)
        {
            return false;
        }
        selection = address;
        return true;
    }

    protected override int OuterProgram(int bank, ushort address) => (selection & 8) switch
    {
        0 => (bank & 15) | ((selection & 3) << 4),
        _ => 0x30 | ((selection >> 2) & 12) | ((address >> 13) & 3)
    };

    protected override int OuterCharacter(int bank) => bank | ((selection & 3) << 7);
}

internal sealed class Bmc348(NromCartridge cartridge) : Mmc3(cartridge)
{
    private int block;

    public override bool WriteLow(ushort address, byte value)
    {
        if ((address & 0xFF00) != 0x6800)
        {
            return false;
        }
        block = value & 12;
        return true;
    }

    public override int ProgramOffset(ushort address)
    {
        if (block == 12 && address >= 0xC000)
        {
            return (base.ProgramOffset((ushort)(address - 0x4000)) | 0x4000) % Cartridge.ProgramRom.Length;
        }
        return base.ProgramOffset(address);
    }

    protected override int OuterProgram(int bank, ushort address) => (block << 2) | (bank & 15);
    protected override int OuterCharacter(int bank) => (block << 5) | (bank & 127);
}

internal sealed class Gn45(NromCartridge cartridge) : Mmc3(cartridge)
{
    private bool writable;
    private int block;

    public override bool WriteLow(ushort address, byte value)
    {
        if (writable || address < 0x6000)
        {
            return false;
        }
        if (address < 0x7000)
        {
            block = address & 0x30;
            writable = (address & 0x80) != 0;
        }
        else
        {
            block = value & 0x30;
        }
        return true;
    }

    protected override int OuterProgram(int bank, ushort address) => block | (bank & 15);
    protected override int OuterCharacter(int bank) => (block << 3) | (bank & 127);
}
