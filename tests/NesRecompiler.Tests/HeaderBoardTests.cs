using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class HeaderBoardTests : BoardFixture
{
    [Test]
    public void small_camerica_should_keep_the_last_bank_fixed_and_switch_the_lower_bank()
    {
        // Arrange
        var small = Start(71, 4, 0);
        var medium = Start(71, 8, 0);

        // Act
        small.Write(0xC000, 0x0D);
        medium.Write(0xC000, 0x0D);

        // Assert
        Assert.That(Banks(small), Is.EqualTo(new[] { 2, 3, 6, 7 }));
        Assert.That(Banks(medium), Is.EqualTo(new[] { 10, 11, 14, 15 }));
    }

    [Test]
    public void camerica_bf9097_should_select_single_screen_independently_of_program()
    {
        // Arrange
        var console = Start(71, 8, 0, 1);
        console.Write(0xC000, 3);

        // Act
        console.Write(0x9000, 0x10);
        Store(console, 0x2000, 7);
        console.Write(0x9000, 0);
        Store(console, 0x2400, 9);
        var second = Video(console, 0x2800);
        console.Write(0x9000, 0x10);

        // Assert
        Assert.That(second, Is.EqualTo(9));
        Assert.That(Video(console, 0x2C00), Is.EqualTo(7));
        Assert.That(Bank(console, 0x8000), Is.EqualTo(6));
    }

    [Test]
    public void golden_five_should_keep_all_groups_on_one_cartridge_and_gate_outer_selection()
    {
        // Arrange
        var console = Start(104, 80, 0);
        var start = Banks(console);

        // Act
        console.Write(0xC000, 0x12);
        console.Write(0x9000, 4);
        var locked = Banks(console);
        console.Write(0x9000, 12);

        // Assert
        Assert.That(start, Is.EqualTo(new[] { 0, 1, 30, 31 }));
        Assert.That(locked, Is.EqualTo(new[] { 4, 5, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 132, 133, 158, 159 }));
    }

    [Test]
    public void dreamtech_should_switch_on_5020_and_keep_ninth_bank_fixed()
    {
        // Arrange
        var console = Start(521, 9, 0);

        // Act
        console.Write(0x5020, 0xFD);
        console.Write(0x5021, 1);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 16, 17 }));
    }

    [Test]
    public void nes20_nrom_should_use_header_ram_flags_and_preserve_the_program_mirror()
    {
        // Arrange
        var image = Image(0, 1, 1, 0);
        image[16] = 0xB3;

        // Act
        var cartridge = NromCartridge.FromINes(image);

        // Assert
        Assert.That(cartridge.MapperNumber, Is.Zero);
        Assert.That(cartridge.ProgramRamSize, Is.Zero);
        Assert.That(cartridge.Read(0xC000), Is.EqualTo(0xB3));
    }
}
