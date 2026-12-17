namespace NesRecompiler.Runtime;

internal abstract class CartridgeMapper(NromCartridge cartridge)
{
    protected NromCartridge Cartridge { get; } = cartridge;
    protected int CharacterMask { get; } = Math.Max(8192, cartridge.CharacterRom.Length) - 1;

    public virtual bool Vertical => Cartridge.VerticalMirroring;
    public virtual int? SingleScreen => null;
    public virtual bool RamEnabled => true;
    public virtual bool RamWritable => RamEnabled;
    public virtual int RamBank => 0;
    public abstract int ProgramOffset(ushort address);
    public virtual int CharacterOffset(int address) => address;
    public virtual void DriveA12(bool high) { }
    public abstract void Write(ushort address, byte value, long cycle);

    public static CartridgeMapper? Create(NromCartridge cartridge) => cartridge.MapperNumber switch
    {
        0 => null,
        1 => new Mmc1(cartridge),
        4 => new Mmc3(cartridge),
        2 or 3 or 7 or 11 or 71 => new DiscreteMapper(cartridge),
        _ => throw new NotSupportedException($"Unsupported iNES mapper {cartridge.MapperNumber}.")
    };
}

internal sealed class DiscreteMapper(NromCartridge cartridge) : CartridgeMapper(cartridge)
{
    private byte selection;

    public override int? SingleScreen => Cartridge.MapperNumber switch
    {
        7 => (selection >> 4) & 1,
        _ => null
    };

    public override int ProgramOffset(ushort address)
    {
        var mask = Cartridge.ProgramRom.Length - 1;
        return Cartridge.MapperNumber switch
        {
            2 or 71 when address >= 0xC000 => (mask & ~0x3FFF) | (address & 0x3FFF),
            2 or 71 => ((selection << 14) | (address & 0x3FFF)) & mask,
            7 => (((selection & 15) << 15) | (address & 0x7FFF)) & mask,
            11 => (((selection & 3) << 15) | (address & 0x7FFF)) & mask,
            _ => address & mask
        };
    }

    public override int CharacterOffset(int address) => Cartridge.MapperNumber switch
    {
        3 => ((selection << 13) | address) & CharacterMask,
        11 => (((selection >> 4) << 13) | address) & CharacterMask,
        _ => address
    };

    public override void Write(ushort address, byte value, long cycle)
    {
        if (Cartridge.MapperNumber == 71 && address < 0xC000)
        {
            return;
        }
        if (Cartridge.Submapper == 2 || (Cartridge.Submapper == 0 && Cartridge.MapperNumber is 2 or 3 or 11))
        {
            value &= Cartridge.ProgramRom.Span[ProgramOffset(address)];
        }
        selection = value;
    }
}
