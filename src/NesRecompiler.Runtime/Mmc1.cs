namespace NesRecompiler.Runtime;

internal sealed class Mmc1(NromCartridge cartridge) : CartridgeMapper(cartridge)
{
    private int shift = 0x10;
    private int control = 0x0C;
    private int lower;
    private int upper;
    private int program;
    private long lastWrite = -2;
    private bool highPage;

    private int Pins => (control & 16) switch
    {
        0 => lower,
        _ when highPage => upper,
        _ => lower
    };

    public override bool Vertical => (control & 3) == 2;
    public override int? SingleScreen => (control & 3) switch
    {
        0 => 0,
        1 => 1,
        _ => null
    };

    public override bool RamEnabled => Enabled(Pins);
    public override int RamBank => Bank(Pins);
    internal bool StableRam => (control & 16) == 0 ||
        (Enabled(lower) == Enabled(upper) && Bank(lower) == Bank(upper));

    private bool Enabled(int pins) => (program & 16) == 0 &&
        (!Cartridge.CharacterRom.IsEmpty || Cartridge.ProgramRom.Length > 262144 ||
            Cartridge.ProgramRamSize > 8192 || (pins & 16) == 0);

    private int Bank(int pins) => Cartridge.ProgramRamSize switch
    {
        16384 => (pins >> 3) & 1,
        32768 => (pins >> 2) & 3,
        _ => 0
    };

    public override int ProgramOffset(ushort address)
    {
        var bank = ((control >> 2) & 3) switch
        {
            0 or 1 => (program & 14) | ((address >> 14) & 1),
            2 when address < 0xC000 => 0,
            3 when address >= 0xC000 => 15,
            _ => program & 15
        };
        bank |= Pins & 16;
        return ((bank << 14) | (address & 0x3FFF)) & (Cartridge.ProgramRom.Length - 1);
    }

    public override int CharacterOffset(int address)
    {
        var bank = (control & 16) switch
        {
            0 => (lower & 30) | (address >> 12),
            _ when address < 4096 => lower,
            _ => upper
        };
        return ((bank << 12) | (address & 4095)) & CharacterMask;
    }

    public override void DriveA12(bool high) => highPage = high;

    internal void ResetProgram()
    {
        control = 0x0C;
        program = 0;
        shift = 0x10;
        lastWrite = -2;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        var consecutive = cycle == lastWrite + 1;
        lastWrite = cycle;
        if ((value & 0x80) != 0)
        {
            control |= 12;
            shift = 0x10;
            return;
        }
        if (consecutive)
        {
            return;
        }
        var complete = (shift & 1) != 0;
        shift = (shift >> 1) | ((value & 1) << 4);
        if (!complete)
        {
            return;
        }
        switch (address >> 13)
        {
            case 4:
                control = shift;
                break;
            case 5:
                lower = shift;
                break;
            case 6:
                upper = shift;
                break;
            case 7:
                program = shift;
                break;
        }
        shift = 0x10;
    }
}
