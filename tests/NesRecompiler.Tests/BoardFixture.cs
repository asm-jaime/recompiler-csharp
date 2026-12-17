using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public abstract class BoardFixture
{
    protected byte[] Image(int mapper, int programBanks, int characterBanks, int? submapper = null)
    {
        var data = new byte[16 + programBanks * 16384 + characterBanks * 8192];
        "NES\x1A"u8.CopyTo(data);
        data[4] = (byte)programBanks;
        data[5] = (byte)characterBanks;
        data[6] = (byte)(mapper << 4);
        data[7] = (byte)(mapper & 0xF0);
        if (submapper is not null || mapper > 255)
        {
            data[7] |= 8;
            data[8] = (byte)((submapper.GetValueOrDefault() << 4) | (mapper >> 8));
            data[9] = (byte)((programBanks >> 8) | ((characterBanks >> 8) << 4));
        }
        for (var bank = 0; bank < programBanks * 2; bank++)
        {
            data[16 + 8192 * bank] = (byte)bank;
        }
        for (var page = 0; page < characterBanks * 8; page++)
        {
            data[16 + programBanks * 16384 + page * 1024] = (byte)page;
        }
        return data;
    }

    protected DendyConsole Start(int mapper, int programBanks, int characterBanks, int? submapper = null)
    {
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image(mapper, programBanks, characterBanks, submapper)));
        console.Write(0x4017, 0x40);
        return console;
    }

    protected int Bank(DendyConsole console, ushort address) => console.ProgramOffset(address) / 8192;

    protected int[] Banks(DendyConsole console) =>
        [Bank(console, 0x8000), Bank(console, 0xA000), Bank(console, 0xC000), Bank(console, 0xE000)];

    protected byte Video(DendyConsole console, int address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Read(0x2007);
        return console.Read(0x2007);
    }

    protected void Store(DendyConsole console, int address, byte value)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Write(0x2007, value);
    }

    protected int[] Pages(DendyConsole console)
    {
        Store(console, 0x2000, 1);
        Store(console, 0x2400, 2);
        Store(console, 0x2800, 3);
        Store(console, 0x2C00, 4);
        return [Video(console, 0x2000), Video(console, 0x2400), Video(console, 0x2800), Video(console, 0x2C00)];
    }

    protected void Run(DendyConsole console, int cycles)
    {
        for (var count = 0; count < cycles; count++)
        {
            console.Read(0);
        }
    }
}
