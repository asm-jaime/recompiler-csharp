using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class LatchMapperTests
{
    private byte[] Image(int mapper, int programBanks, int characterBanks, int submapper = 0)
    {
        var image = new byte[16 + programBanks * 16384 + characterBanks * 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = (byte)programBanks;
        image[5] = (byte)characterBanks;
        image[6] = (byte)((mapper & 15) << 4);
        image[7] = (byte)(mapper & 0xF0);
        if (submapper != 0)
        {
            image[7] |= 8;
            image[8] = (byte)(submapper << 4);
        }
        for (var page = 0; page < characterBanks * 8; page++)
        {
            image[16 + programBanks * 16384 + page * 1024] = (byte)page;
        }
        return image;
    }

    private DendyConsole Start(byte[] image) => DendyConsole.PowerOn(NromCartridge.FromINes(image));

    private int[] Banks(DendyConsole console) =>
        [console.ProgramOffset(0x8000) >> 13, console.ProgramOffset(0xC000) >> 13];

    private byte Video(DendyConsole console, int address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Read(0x2007);
        return console.Read(0x2007);
    }

    [Test]
    public void mapper228_should_decode_chip_bank_and_pattern_from_address_and_data()
    {
        // Arrange
        var console = Start(Image(228, 64, 64));

        // Act
        console.Write((ushort)(0x8000 | (1 << 11) | (3 << 6) | 0x20 | 5), 2);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 2 * 0x23, 2 * 0x23 }));
        Assert.That(Video(console, 0), Is.EqualTo(((5 << 2) | 2) * 8 & 0xFF));
    }

    [Test]
    public void mapper057_should_combine_both_registers()
    {
        // Arrange
        var console = Start(Image(57, 16, 16));

        // Act
        console.Write(0x8000, 0x41);
        console.Write(0x8800, 0x72);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 6 }));
        Assert.That(Video(console, 0), Is.EqualTo(11 * 8));
    }

    [Test]
    public void mapper226_should_use_both_registers_for_the_program_bank()
    {
        // Arrange
        var console = Start(Image(226, 128, 0));

        // Act
        console.Write(0x8000, 0xA3);
        console.Write(0x8001, 1);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 2 * 0x63, 2 * 0x63 }));
    }

    [Test]
    public void mapper232_should_keep_the_last_page_of_the_selected_block()
    {
        // Arrange
        var console = Start(Image(232, 16, 0));

        // Act
        console.Write(0x8000, 0x10);
        console.Write(0xC000, 1);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 2 * 9, 2 * 11 }));
    }

    [Test]
    public void mapper034_should_act_as_bnrom_without_pattern_rom_and_nina_with_it()
    {
        // Arrange
        var bnrom = Start(Image(34, 8, 0));
        var nina = Start(Image(34, 4, 8));

        // Act
        bnrom.Write(0x8000, 3);
        nina.Write(0x7FFD, 1);
        nina.Write(0x7FFF, 5);

        // Assert
        Assert.That(Banks(bnrom), Is.EqualTo(new[] { 12, 14 }));
        Assert.That(Banks(nina), Is.EqualTo(new[] { 4, 6 }));
        Assert.That(Video(nina, 0x1000), Is.EqualTo(20));
        Assert.That(nina.ProgramRam[0x1FFF], Is.EqualTo(5));
    }

    [Test]
    public void sachen150_should_select_banks_through_indexed_registers()
    {
        // Arrange
        var console = Start(Image(150, 8, 8));

        // Act
        console.Write(0x4100, 5);
        console.Write(0x4101, 2);
        console.Write(0x4100, 6);
        console.Write(0x4101, 3);
        var readBack = console.Read(0x4101);

        // Assert
        Assert.That(Banks(console)[0], Is.EqualTo(8));
        Assert.That(Video(console, 0), Is.EqualTo(24));
        Assert.That(readBack, Is.EqualTo(3));
    }

    [Test]
    public void caltron41_should_take_inner_pattern_bits_only_in_the_upper_program_banks()
    {
        // Arrange
        var console = Start(Image(41, 16, 16));

        // Act
        console.Write(0x6004 | (2 << 3), 0);
        console.Write(0x8000, 3);

        // Assert
        Assert.That(Banks(console)[0], Is.EqualTo(16));
        Assert.That(Video(console, 0), Is.EqualTo(11 * 8));
    }

    [Test]
    public void mapper240_should_switch_banks_in_the_expansion_area()
    {
        // Arrange
        var console = Start(Image(240, 16, 16));

        // Act
        console.Write(0x4120, 0x35);

        // Assert
        Assert.That(Banks(console)[0], Is.EqualTo(12));
        Assert.That(Video(console, 0), Is.EqualTo(40));
    }

    [Test]
    public void color_dreams46_should_combine_outer_and_inner_registers()
    {
        // Arrange
        var console = Start(Image(46, 64, 64));

        // Act
        console.Write(0x6000, 0x21);
        console.Write(0x8000, 0x31);

        // Assert
        Assert.That(Banks(console)[0], Is.EqualTo(3 * 4));
        Assert.That(Video(console, 0), Is.EqualTo((0x13 * 8) & 0xFF));
    }

    [Test]
    public void jaleco87_should_swap_the_two_pattern_bits()
    {
        // Arrange
        var console = Start(Image(87, 2, 4));

        // Act
        console.Write(0x6000, 1);

        // Assert
        Assert.That(Video(console, 0), Is.EqualTo(16));
    }

    [Test]
    public void address_latches_should_decode_program_banks_and_mirroring()
    {
        // Arrange
        var mapper200 = Start(Image(200, 16, 8));
        var mapper061 = Start(Image(61, 32, 0));
        var mapper202 = Start(Image(202, 16, 8));
        var mapper231 = Start(Image(231, 32, 0));
        var mapper204 = Start(Image(204, 8, 8));

        // Act
        mapper200.Write(0x8005, 0);
        mapper061.Write(0x8000 | 0x10 | 0x20 | 3, 0);
        mapper202.Write(0x8009, 0);
        mapper231.Write(0x8000 | 0x20 | 0x0A, 0);
        mapper204.Write(0x8006, 0);

        // Assert
        Assert.That(Banks(mapper200), Is.EqualTo(new[] { 10, 10 }));
        Assert.That(Banks(mapper061), Is.EqualTo(new[] { 14, 14 }));
        Assert.That(Banks(mapper202), Is.EqualTo(new[] { 8, 10 }));
        Assert.That(Banks(mapper231), Is.EqualTo(new[] { 20, 22 }));
        Assert.That(Banks(mapper204), Is.EqualTo(new[] { 12, 14 }));
    }

    [Test]
    public void sunsoft93_should_switch_the_lower_16k_and_fix_the_last()
    {
        // Arrange
        var console = Start(Image(93, 8, 0));

        // Act
        console.Write(0x8000, 0x31);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 14 }));
    }
}
