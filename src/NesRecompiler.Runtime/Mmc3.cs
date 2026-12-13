namespace NesRecompiler.Runtime;

internal sealed class Mmc3(NromCartridge cartridge)
{
    private readonly byte[] banks = new byte[8];
    private byte select;
    private byte reload;
    private byte counter;
    private bool reloadPending;
    private bool enabled;
    private byte ramControl = 0x80;

    public bool Interrupt { get; private set; }
    public bool Vertical { get; private set; } = cartridge.VerticalMirroring;
    public bool RamEnabled => (ramControl & 0x80) != 0;
    public bool RamWritable => (ramControl & 0xC0) == 0x80;

    public int ProgramOffset(ushort address)
    {
        var last = cartridge.ProgramRom.Length / 8192 - 1;
        var bank = (address >> 13) switch
        {
            7 => last,
            5 => banks[7],
            4 when (select & 64) == 0 => banks[6],
            6 when (select & 64) != 0 => banks[6],
            _ => last - 1
        };
        return (bank & last) * 8192 + (address & 8191);
    }

    public int CharacterOffset(int address)
    {
        var page = (address >> 10) ^ ((select >> 5) & 4);
        var bank = page switch
        {
            < 4 => (banks[page >> 1] & 254) | (page & 1),
            _ => banks[page - 2]
        };
        return (bank * 1024 + (address & 1023)) & (cartridge.CharacterRom.Length - 1);
    }

    public void Write(ushort address, byte value)
    {
        switch (address & 0xE001)
        {
            case 0x8000:
                select = value;
                break;
            case 0x8001:
                banks[select & 7] = value;
                break;
            case 0xA000:
                Vertical = (value & 1) == 0;
                break;
            case 0xA001:
                ramControl = value;
                break;
            case 0xC000:
                reload = value;
                break;
            case 0xC001:
                reloadPending = true;
                break;
            case 0xE000:
                enabled = false;
                Interrupt = false;
                break;
            case 0xE001:
                enabled = true;
                break;
        }
    }

    public void ClockCounter()
    {
        if (reloadPending || counter == 0)
        {
            counter = reload;
            reloadPending = false;
        }
        else
        {
            counter--;
        }
        Interrupt |= enabled && counter == 0;
    }
}
