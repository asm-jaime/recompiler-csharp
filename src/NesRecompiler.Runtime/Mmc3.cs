namespace NesRecompiler.Runtime;

internal class Mmc3(NromCartridge cartridge) : CartridgeMapper(cartridge)
{
    private readonly byte[] banks = (cartridge.MapperNumber, cartridge.Submapper) switch
    {
        (4, > 0) => new byte[8],
        _ => [0, 2, 4, 5, 6, 7, 0, 1]
    };
    private byte select;
    protected Span<byte> Registers => banks;
    protected byte Selection => select;
    internal virtual ReadOnlySpan<byte> BankRegisters => banks;
    internal virtual byte BankSelection => select;
    private byte reload;
    private byte counter;
    private bool reloadPending;
    private bool enabled;
    private byte ramControl = (cartridge.MapperNumber, cartridge.Submapper) switch
    {
        (4, 1) => 0,
        _ => 0x80
    };
    private int divider;
    private int scrambling;
    private bool a12;
    private int lowCycles = 3;
    private int Revision => Cartridge.MapperNumber switch { 4 => Cartridge.Submapper, 12 or 114 => 4, _ => 0 };
    public bool InternalRam => Revision == 1;
    public bool Scrambled => Revision == 5;

    private bool interrupt;
    public override bool Interrupt => interrupt;
    private bool vertical = true;
    public override bool Vertical => Revision switch
    {
        2 => Cartridge.VerticalMirroring,
        _ => vertical
    };
    public override bool RamEnabled => (ramControl & 0x80) != 0;
    public override bool RamWritable => (ramControl & 0xC0) == 0x80;

    public byte ReadInternal(ushort address, byte[] ram, byte openBus)
    {
        if (address < 0x7000 || (ramControl & 0xA0) == 0)
        {
            return openBus;
        }
        if ((Permissions(address) & 2) == 0)
        {
            return 0;
        }
        return ram[address & 1023];
    }

    public void WriteInternal(ushort address, byte[] ram, byte value)
    {
        if (address >= 0x7000 && Permissions(address) == 3)
        {
            ram[address & 1023] = value;
        }
    }

    private int Permissions(ushort address) => (address & 512) switch
    {
        0 => (ramControl >> 4) & 3,
        _ => ramControl >> 6
    };

    public override int ProgramOffset(ushort address)
    {
        var last = Cartridge.ProgramRom.Length / 8192 - 1;
        var bank = (address >> 13) switch
        {
            7 => last,
            5 => banks[7],
            4 when (select & 64) == 0 => banks[6],
            6 when (select & 64) != 0 => banks[6],
            _ => last - 1
        };
        if (Scrambled)
        {
            ReadOnlySpan<int> lines = [0x0132, 0x1023, 0x3210, 0x2301];
            bank = Permute(bank, lines[scrambling & 3], 1, 4);
        }
        bank = OuterProgram(bank, address);
        if (Cartridge.MapperNumber == 4 && (last & (last + 1)) != 0)
        {
            return bank % (last + 1) * 8192 + (address & 8191);
        }
        return (bank & last) * 8192 + (address & 8191);
    }

    public override int CharacterOffset(int address)
    {
        var bank = CharacterBank(address);
        var offset = bank * 1024 + (address & 1023);
        if ((CharacterMask & (CharacterMask + 1)) != 0)
        {
            return offset % (CharacterMask + 1);
        }
        return offset & CharacterMask;
    }

    protected int CharacterPage(int address) => (address >> 10) ^ ((select >> 5) & 4);

    protected int CharacterBank(int address)
    {
        var page = CharacterPage(address);
        var bank = page switch
        {
            < 4 => (banks[page >> 1] & 254) | (page & 1),
            _ => banks[page - 2]
        };
        if (Scrambled)
        {
            ReadOnlySpan<int> lines = [0x125403, 0x450132, 0x543210, 0x351024, 0x204513, 0x154302, 0x503241, 0x215430];
            bank = Permute(bank, lines[scrambling], 2, 6);
        }
        return OuterCharacter(bank);
    }

    protected virtual int OuterProgram(int bank, ushort address) => bank;

    protected virtual int OuterCharacter(int bank) => bank;

    private int Permute(int bank, int lines, int start, int count)
    {
        var result = bank & ~(((1 << count) - 1) << start);
        for (var bit = 0; bit < count; bit++)
        {
            result |= ((bank >> (start + (lines & 15))) & 1) << (start + bit);
            lines >>= 4;
        }
        return result;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Scrambled && (address & 0xF000) == 0x5000)
        {
            scrambling = value & 7;
            return;
        }
        switch (address & 0xE001)
        {
            case 0x8000:
                select = value;
                if (InternalRam && (select & 32) == 0)
                {
                    ramControl = 0;
                }
                break;
            case 0x8001:
                banks[select & 7] = value;
                break;
            case 0xA000:
                vertical = (value & 1) == 0;
                break;
            case 0xA001:
                if (!InternalRam || (select & 32) != 0)
                {
                    ramControl = value;
                }
                break;
            case 0xC000:
                reload = value;
                break;
            case 0xC001:
                reloadPending = true;
                divider = 0;
                break;
            case 0xE000:
                enabled = false;
                interrupt = false;
                break;
            case 0xE001:
                enabled = true;
                break;
        }
    }

    public override void ClockCpu()
    {
        if (!a12 && lowCycles < 3)
        {
            lowCycles++;
        }
    }

    public override void DriveA12(bool high)
    {
        if (high == a12)
        {
            return;
        }
        a12 = high;
        if (Revision == 3)
        {
            if (!high)
            {
                if (divider == 0)
                {
                    ClockCounter();
                }
                divider = (divider + 1) & 7;
            }
            return;
        }
        if (!high)
        {
            lowCycles = 0;
            return;
        }
        if (lowCycles >= 3)
        {
            ClockCounter();
        }
    }

    protected virtual void ClockCounter()
    {
        var transition = counter != 0 || reloadPending;
        if (reloadPending || counter == 0)
        {
            counter = reload;
            reloadPending = false;
        }
        else
        {
            counter--;
        }
        interrupt |= enabled && counter == 0 && (Revision != 4 || transition);
    }
}
