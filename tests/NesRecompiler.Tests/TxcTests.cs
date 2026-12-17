using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class TxcTests : BoardFixture
{
    [Test]
    public void txc_22000_should_latch_program_separately_from_character_and_preserve_open_bus()
    {
        // Arrange
        var console = Start(36, 8, 16);

        // Act
        console.Write(0x4102, 0x30);
        console.Write(0x4100, 0);
        console.Write(0x4200, 6);
        var pending = Banks(console);
        console.Write(0x8000, 0x85);
        var low = console.Read(0x4100);

        // Assert
        Assert.That(pending, Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(low, Is.EqualTo(0xB5));
        Assert.That(Video(console, 0x0000), Is.EqualTo(48));
    }

    [Test]
    public void txc_22211a_should_support_increment_and_read_the_accumulator_with_open_bus()
    {
        // Arrange
        var console = Start(132, 4, 4);

        // Act
        console.Write(0x4102, 5);
        console.Write(0x4100, 0);
        console.Write(0x4103, 1);
        console.Write(0x4100, 0);
        console.Write(0x8000, 0xB2);
        var value = console.Read(0x4100);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(16));
        Assert.That(value, Is.EqualTo(0xB6));
    }

    [Test]
    public void txc_22211b_should_reverse_six_data_bits_and_latch_inverted_character_selection()
    {
        // Arrange
        var console = Start(172, 2, 4);

        // Act
        console.Write(0x4102, 0x18);
        console.Write(0x4100, 0);
        console.Write(0x8000, 0xC0);
        var value = console.Read(0x4100);
        var vertical = Pages(console);
        console.Write(0x4101, 0);
        console.Write(0x8000, 0);

        // Assert
        Assert.That(Video(console, 0x0000), Is.EqualTo(8));
        Assert.That(value, Is.EqualTo(0xE7));
        Assert.That(vertical, Is.EqualTo(new[] { 3, 4, 3, 4 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void txc_22211c_should_route_the_y_flag_to_character_bank_bit_one()
    {
        // Arrange
        var console = Start(173, 2, 8);

        // Act
        console.Write(0x4102, 3);
        console.Write(0x4100, 0);
        console.Write(0x8000, 0);
        var original = Video(console, 0);
        console.Write(0x4101, 1);

        // Assert
        Assert.That(original, Is.EqualTo(56));
        Assert.That(Video(console, 0x0000), Is.EqualTo(40));
    }

    [Test]
    public void sachen_143_should_read_the_complement_of_the_six_low_address_bits()
    {
        // Arrange
        var console = Start(143, 2, 1);

        // Act
        var first = console.Read(0x4100);
        var second = console.Read(0x57A8);

        // Assert
        Assert.That(first, Is.EqualTo(0x7F));
        Assert.That(second, Is.EqualTo(0x57));
    }

    [Test]
    public void sachen_147_should_rotate_the_chip_data_and_split_the_register_between_banks()
    {
        // Arrange
        var console = Start(147, 8, 16);

        // Act
        console.Write(0x4102, 0xA8);
        console.Write(0x4100, 0);
        console.Write(0x8000, 0);
        var value = console.Read(0x4100);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(16));
        Assert.That(value, Is.EqualTo(0x57));
    }

    [Test]
    public void sachen_148_should_resolve_bus_conflicts_before_latching_banks()
    {
        // Arrange
        var console = WithConflicts(148, 4, 8);

        // Act
        console.Write(0x8123, 0x0B);
        var selected = Banks(console);
        var page = Video(console, 0);
        console.Write(0x8001, 0x0B);

        // Assert
        Assert.That(selected, Is.EqualTo(new[] { 4, 5, 6, 7 }));
        Assert.That(page, Is.EqualTo(24));
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(Video(console, 0x0000), Is.Zero);
    }

    [Test]
    public void sachen_149_should_select_the_character_page_from_the_high_bit()
    {
        // Arrange
        var console = Start(149, 2, 2);

        // Act
        console.Write(0x8000, 127);
        var lower = Video(console, 0);
        console.Write(0x8000, 128);

        // Assert
        Assert.That(lower, Is.Zero);
        Assert.That(Video(console, 0x0000), Is.EqualTo(8));
    }

    private DendyConsole WithConflicts(int mapper, int programBanks, int characterBanks, int? submapper = null)
    {
        var image = Image(mapper, programBanks, characterBanks, submapper);
        for (var bank = 0; bank < programBanks * 2; bank++)
        {
            image[16 + bank * 8192 + 0x123] = 0xFF;
        }
        return DendyConsole.PowerOn(NromCartridge.FromINes(image));
    }
}
