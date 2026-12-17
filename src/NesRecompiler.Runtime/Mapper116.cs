namespace NesRecompiler.Runtime;

internal sealed class Mapper116 : Mmc3
{
    private readonly Mmc1 serial;
    private readonly int[] characters = [255, 255, 255, 255, 4, 5, 6, 7];
    private readonly int[] programs = [0, 1, -2, -1];
    private bool vertical = true;
    private int mode;
    private int outerCharacter;

    public Mapper116(NromCartridge cartridge) : base(cartridge)
    {
        serial = new Mmc1(cartridge);
        base.Write(0x8000, 6, 0);
        base.Write(0x8001, 0xFC, 0);
        base.Write(0x8000, 7, 0);
        base.Write(0x8001, 0xFD, 0);
        base.Write(0x8000, 0, 0);
    }

    public override bool Vertical => mode switch
    {
        0 => vertical,
        1 => base.Vertical,
        _ => serial.Vertical
    };

    public override int? SingleScreen => mode switch
    {
        2 or 3 => serial.SingleScreen,
        _ => null
    };

    public override bool Interrupt => mode == 1 && base.Interrupt;

    public override void DriveA12(bool high)
    {
        if (mode == 1)
        {
            base.DriveA12(high);
        }
    }

    public override int ProgramOffset(ushort address) => mode switch
    {
        0 => ((programs[(address >> 13) & 3] << 13) | (address & 8191)) & (Cartridge.ProgramRom.Length - 1),
        1 => base.ProgramOffset(address),
        _ => serial.ProgramOffset(address)
    };

    public override int CharacterOffset(int address) => mode switch
    {
        0 => (outerCharacter | (characters[address >> 10] << 10) | (address & 1023)) & CharacterMask,
        1 => (outerCharacter | base.CharacterOffset(address)) & CharacterMask,
        _ => serial.CharacterOffset(address)
    };

    public override bool WriteLow(ushort address, byte value)
    {
        if ((address & 0x4100) != 0x4100)
        {
            return false;
        }
        mode = value & 3;
        outerCharacter = (value & 4) << 16;
        if ((address & 1) != 0)
        {
            serial.ResetProgram();
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        if (mode >= 2)
        {
            serial.Write(address, value, cycle);
        }
        else if (mode == 1)
        {
            if ((address & 0xE001) != 0xA001)
            {
                base.Write(address, value, cycle);
            }
        }
        else if (address is >= 0xB000 and <= 0xE003)
        {
            var index = (((address >> 12) - 11) << 1) | ((address >> 1) & 1);
            var shift = (address & 1) * 4;
            characters[index] = (characters[index] & ~(15 << shift)) | ((value & 15) << shift);
        }
        else
        {
            switch (address >> 12)
            {
                case 8:
                    programs[0] = value;
                    break;
                case 9:
                    vertical = (value & 1) == 0;
                    break;
                case 10:
                    programs[1] = value;
                    break;
            }
        }
    }
}
