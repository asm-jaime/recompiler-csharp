namespace NesRecompiler.Runtime;

internal sealed class OneBus : BankedMapper
{
    private readonly byte[] cpu = new byte[16];
    private readonly byte[] video = new byte[16];
    private readonly int characterBytes;
    private int reload;
    private int count;
    private bool pending;
    private bool enabled;
    private bool interrupt;

    public OneBus(NromCartridge cartridge) : base(cartridge)
    {
        characterBytes = cartridge.CharacterRom.Length switch
        {
            0 => cartridge.ProgramRom.Length,
            var size => size
        };
        if (cartridge.Submapper == 1 && !cartridge.CharacterRom.IsEmpty)
        {
            cpu[8] = 1;
            ReadOnlySpan<byte> initial = [4, 5, 6, 7, 0, 2];
            initial.CopyTo(video.AsSpan(2));
        }
        UpdateProgram();
    }

    public override bool Interrupt => interrupt;
    public override bool Vertical => (cpu[6] & 1) == 0;

    public override void LineRendered(int line)
    {
        var previous = count;
        if (pending || count == 0)
        {
            count = reload;
            pending = false;
        }
        else
        {
            count--;
        }
        interrupt |= previous != 0 && count == 0 && enabled;
    }

    public void WriteVideo(ushort address, byte value)
    {
        var register = address & 15;
        if (Cartridge.Submapper == 1 && register is >= 2 and <= 7)
        {
            ReadOnlySpan<byte> waixing = [3, 2, 7, 6, 5, 4];
            register = waixing[register - 2];
        }
        video[register] = value;
    }

    public override int CharacterOffset(int address)
    {
        ReadOnlySpan<byte> shifts = [0, 1, 2, 0, 3, 4, 5, 0];
        var mask = 255 >> shifts[video[10] & 7];
        var outer = ((cpu[0] & 15) << 11) | ((video[8] & 0x70) << 4) | (video[10] & ~mask);
        var slot = (address >> 10) ^ ((cpu[5] & 128) >> 5);
        var inner = slot switch
        {
            < 4 => (video[6 + (slot >> 1)] & 254) | (slot & 1),
            _ => video[slot - 2]
        };
        return (((outer | (inner & mask)) << 10) | (address & 1023)) % characterBytes;
    }

    private void UpdateProgram()
    {
        var mode = cpu[11] & 7;
        var mask = mode switch
        {
            7 => 255,
            _ => 63 >> mode
        };
        var outer = ((cpu[0] & 240) << 4) | (cpu[10] & ~mask);
        var swap = (cpu[5] & 64) >> 5;
        var third = (cpu[11] & 64) switch
        {
            0 => 254,
            _ => cpu[9]
        };
        SetProgram8(swap, outer | (cpu[7] & mask));
        SetProgram8(1, outer | (cpu[8] & mask));
        SetProgram8(swap ^ 2, outer | (third & mask));
        SetProgram8(3, outer | mask);
    }

    public override bool WriteLow(ushort address, byte value)
    {
        if (address is < 0x4100 or > 0x410F)
        {
            return false;
        }
        switch (address & 15)
        {
            case 1:
                reload = value & 254;
                break;
            case 2:
                pending = true;
                break;
            case 3:
                enabled = false;
                interrupt = false;
                break;
            case 4:
                enabled = true;
                break;
            default:
                cpu[address & 15] = value;
                UpdateProgram();
                break;
        }
        return true;
    }

    public override void Write(ushort address, byte value, long cycle)
    {
        switch (address & 0xE001)
        {
            case 0x8000:
                WriteLow(0x4105, (byte)((cpu[5] & 0x38) | (value & 0xC7)));
                break;
            case 0x8001:
                var register = cpu[5] & 7;
                if (register >= 6)
                {
                    WriteLow((ushort)(0x4101 + register), value);
                }
                else
                {
                    WriteVideo((ushort)(0x2012 + (register + 4) % 6), value);
                }
                break;
            case 0xA000:
                cpu[6] = value;
                break;
            case 0xC000:
                WriteLow(0x4101, value);
                break;
            case 0xC001:
                WriteLow(0x4102, value);
                break;
            case 0xE000:
                WriteLow(0x4103, value);
                break;
            case 0xE001:
                WriteLow(0x4104, value);
                break;
        }
    }
}
