namespace NesRecompiler.Runtime;

internal sealed class BandaiFcg : BankedMapper
{
    private readonly byte[] characters = new byte[8];
    private int program;
    private int outer;
    private bool enabled;
    private int counter;
    private int reload;
    private bool interrupt;
    private bool ramEnabled = true;

    public BandaiFcg(NromCartridge cartridge) : base(cartridge) => SetProgram16(1, 0x0F);

    private bool DirectCounter => Cartridge.MapperNumber == 16 && Cartridge.Submapper == 4;
    private bool HasSaveRam => Cartridge.MapperNumber == 153 ||
        (Cartridge.MapperNumber == 16 && Cartridge.ProgramRom.Length == 512 * 1024 && Cartridge.CharacterRom.IsEmpty);
    private bool LowRegisters => Cartridge.MapperNumber == 16 && Cartridge.Submapper != 5 && !HasSaveRam;
    private bool HighRegisters => !DirectCounter;
    private bool OuterProgram => Cartridge.MapperNumber == 153 || Cartridge.ProgramRom.Length >= 0x20 * 16384;

    public override bool Interrupt => interrupt;
    public override bool RamEnabled => ramEnabled;

    public override void ClockCpu()
    {
        if (!enabled)
        {
            return;
        }
        if (counter == 0)
        {
            interrupt = true;
        }
        counter = (counter - 1) & 0xFFFF;
    }

    public override byte? ReadLow(ushort address) => address switch
    {
        >= 0x6000 when !HasSaveRam => 0,
        _ => null
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if (address < 0x6000 || !LowRegisters)
        {
            return false;
        }
        WriteRegister(address, value);
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (HighRegisters)
        {
            WriteRegister(address, value);
        }
    }

    private void WriteRegister(ushort address, byte value)
    {
        switch (address & 0x0F)
        {
            case < 8:
                WriteCharacter(address & 7, value);
                break;
            case 8:
                program = value & 0x0F;
                SetProgram16(0, program | outer);
                break;
            case 9:
                Mirroring = (value & 3) switch
                {
                    0 => Mirroring.Vertical,
                    1 => Mirroring.Horizontal,
                    2 => Mirroring.ScreenLow,
                    _ => Mirroring.ScreenHigh
                };
                break;
            case 0x0A:
                enabled = (value & 1) != 0;
                if (!DirectCounter)
                {
                    counter = reload;
                }
                interrupt = false;
                break;
            case 0x0B when DirectCounter:
                counter = (counter & 0xFF00) | value;
                break;
            case 0x0B:
                reload = (reload & 0xFF00) | value;
                break;
            case 0x0C when DirectCounter:
                counter = (counter & 0xFF) | (value << 8);
                break;
            case 0x0C:
                reload = (reload & 0xFF) | (value << 8);
                break;
            case 0x0D when HasSaveRam:
                ramEnabled = (value & 0x20) != 0;
                break;
        }
    }

    private void WriteCharacter(int slot, byte value)
    {
        characters[slot] = value;
        if (OuterProgram)
        {
            outer = 0;
            foreach (var register in characters)
            {
                outer |= (register & 1) << 4;
            }
            SetProgram16(0, program | outer);
            SetProgram16(1, 0x0F | outer);
        }
        else if (!Cartridge.CharacterRom.IsEmpty)
        {
            SetCharacter1(slot, value);
        }
    }
}
