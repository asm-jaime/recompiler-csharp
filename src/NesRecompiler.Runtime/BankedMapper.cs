namespace NesRecompiler.Runtime;

internal enum Mirroring
{
    Header,
    Vertical,
    Horizontal,
    ScreenLow,
    ScreenHigh,
    Custom
}

internal abstract class BankedMapper : CartridgeMapper
{
    private readonly int[] programBanks = [0, 1, -2, -1];
    private readonly int[] characterBanks = [0, 1, 2, 3, 4, 5, 6, 7];
    private readonly int[] namePages = [0, 1, 0, 1];
    private readonly int programCount;
    private readonly int characterCount;

    protected BankedMapper(NromCartridge cartridge) : base(cartridge)
    {
        programCount = Math.Max(1, cartridge.ProgramRom.Length / 8192);
        characterCount = cartridge.CharacterRom.Length switch
        {
            0 when cartridge.MapperNumber == 6 => 32,
            0 => Math.Max(8, cartridge.CharacterRamSize / 1024),
            _ => cartridge.CharacterRom.Length / 1024
        };
    }

    protected Mirroring Mirroring { get; set; } = Mirroring.Header;
    protected void SetMirroring(int value)
    {
        Mirroring = (value & 3) switch
        {
            0 => Mirroring.Vertical,
            1 => Mirroring.Horizontal,
            2 => Mirroring.ScreenLow,
            _ => Mirroring.ScreenHigh
        };
    }

    protected int ProgramBankCount8 => programCount;
    protected int CharacterBankCount1 => characterCount;

    public override bool Vertical => Mirroring switch
    {
        Mirroring.Vertical => true,
        Mirroring.Header => Cartridge.VerticalMirroring,
        _ => false
    };

    public override int? SingleScreen => Mirroring switch
    {
        Mirroring.ScreenLow => 0,
        Mirroring.ScreenHigh => 1,
        _ => null
    };

    public override int? NamePage(int quadrant) => Mirroring switch
    {
        Mirroring.Custom => namePages[quadrant & 3],
        _ => null
    };

    protected void SetNamePages(int first, int second, int third, int fourth)
    {
        namePages[0] = first;
        namePages[1] = second;
        namePages[2] = third;
        namePages[3] = fourth;
        Mirroring = Mirroring.Custom;
    }

    public override int ProgramOffset(ushort address)
    {
        var bank = Wrap(programBanks[(address >> 13) & 3], programCount);
        return (bank << 13) | (address & 0x1FFF);
    }

    public override int CharacterOffset(int address)
    {
        var bank = Wrap(characterBanks[(address >> 10) & 7], characterCount);
        return (bank << 10) | (address & 0x3FF);
    }

    protected void SetProgram8(int slot, int bank) => programBanks[slot] = bank;

    protected void SetProgram16(int slot, int bank)
    {
        programBanks[slot * 2] = bank * 2;
        programBanks[slot * 2 + 1] = bank * 2 + 1;
    }

    protected void SetProgram32(int bank)
    {
        SetProgram16(0, bank * 2);
        SetProgram16(1, bank * 2 + 1);
    }

    protected void SetCharacter1(int slot, int bank) => characterBanks[slot] = bank;

    protected void SetCharacter2(int slot, int bank)
    {
        characterBanks[slot * 2] = bank * 2;
        characterBanks[slot * 2 + 1] = bank * 2 + 1;
    }

    protected void SetCharacter4(int slot, int bank)
    {
        for (var page = 0; page < 4; page++)
        {
            characterBanks[slot * 4 + page] = bank * 4 + page;
        }
    }

    protected void SetCharacter8(int bank)
    {
        SetCharacter4(0, bank * 2);
        SetCharacter4(1, bank * 2 + 1);
    }

    private int Wrap(int bank, int count) => ((bank % count) + count) % count;
}
