namespace NesRecompiler.Runtime;

internal sealed class GoldenFive : BankedMapper
{
    private int outer;
    private int inner;

    public GoldenFive(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(1, 15);
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (address >= 0xC000)
        {
            inner = value & 15;
        }
        else if (address <= 0x9FFF && (value & 8) != 0)
        {
            outer = (value & 7) << 4;
        }
        SetProgram16(0, outer | inner);
        SetProgram16(1, outer | 15);
    }
}

internal sealed class DreamTech : BankedMapper
{
    public DreamTech(NromCartridge cartridge) : base(cartridge)
    {
        SetProgram16(1, 8);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address != 0x5020)
        {
            return false;
        }
        SetProgram16(0, value & 7);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle) { }
}
