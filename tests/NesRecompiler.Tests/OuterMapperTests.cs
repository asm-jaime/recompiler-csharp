using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OuterMapperTests : BoardFixture
{
    [Test]
    public void mapper_287_should_use_address_for_outer_mmc3_and_fixed_32k_modes()
    {
        // Arrange
        var console = Start(287, 32, 32);
        console.Write(0x6001, 0);
        var first = Banks(console);
        var page = Video(console, 0);

        // Act
        console.Write(0x6028, 0);

        // Assert
        Assert.That(first, Is.EqualTo(new[] { 16, 17, 30, 31 }));
        Assert.That(page, Is.EqualTo(128));
        Assert.That(Banks(console), Is.EqualTo(new[] { 56, 57, 58, 59 }));
    }

    [Test]
    public void gkcx1_should_decode_program_and_character_from_distinct_address_lines()
    {
        // Arrange
        var console = Start(288, 8, 8);

        // Act
        console.Write(0x8016, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0), Is.EqualTo(48));
    }

    [Test]
    public void mapper_289_should_allow_inner_program_to_be_disabled()
    {
        // Arrange
        var console = Start(289, 32, 0);
        console.Write(0x6001, 16);
        console.Write(0x6000, 2);
        console.Write(0x8000, 5);
        var inner = Banks(console);

        // Act
        console.Write(0x7000, 12);
        console.Write(0x8000, 3);

        // Assert
        Assert.That(inner, Is.EqualTo(new[] { 42, 43, 46, 47 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 32, 33, 32, 33 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_300_should_repeat_the_program_and_follow_its_character_bank()
    {
        // Arrange
        var console = Start(300, 8, 8);

        // Act
        console.Write(0x8000, 0x17);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(Video(console, 0), Is.EqualTo(40));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_314_should_boot_in_bank_seven_and_decode_the_low_registers()
    {
        // Arrange
        var console = Start(314, 64, 32);
        var initial = Banks(console);

        // Act
        console.Write(0x5001, 0x8A);
        console.Write(0x5002, 5);
        console.Write(0x5000, 0xA6);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 14, 15, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 40, 41, 42, 43 }));
        Assert.That(Video(console, 0), Is.EqualTo(184));
    }

    [Test]
    public void mapper_331_should_select_two_character_halves_in_the_same_outer_group()
    {
        // Arrange
        var console = Start(331, 32, 64);
        console.Write(0xA000, 0x1D);
        console.Write(0xC000, 0x20);
        console.Write(0xE000, 1);
        var banked = Banks(console);

        // Act
        console.Write(0xE000, 9);

        // Assert
        Assert.That(banked, Is.EqualTo(new[] { 26, 27, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 24, 25, 26, 27 }));
        Assert.That(Video(console, 0), Is.EqualTo(140));
        Assert.That(Video(console, 0x1000), Is.EqualTo(144));
    }

    [Test]
    public void mapper_348_should_repeat_two_mmc3_registers_in_the_last_block()
    {
        // Arrange
        var console = Start(348, 32, 64);
        console.Write(0x6800, 4);
        var regular = Banks(console);

        // Act
        console.Write(0x68FF, 12);
        console.Write(0x8000, 6);
        console.Write(0x8001, 4);

        // Assert
        Assert.That(regular, Is.EqualTo(new[] { 16, 17, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 52, 49, 54, 51 }));
        Assert.That(Video(console, 0), Is.EqualTo(128));
    }

    [Test]
    public void gn45_should_lock_outer_bank_and_hand_the_window_to_ram()
    {
        // Arrange
        var image = Image(366, 32, 64);
        image[10] = 7;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        console.Write(0x7000, 0x20);
        var first = Banks(console);

        // Act
        console.Write(0x6090, 0);
        console.Write(0x6030, 0x66);
        console.Write(0x7020, 0x37);

        // Assert
        Assert.That(first, Is.EqualTo(new[] { 32, 33, 46, 47 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 16, 17, 30, 31 }));
        Assert.That(console.Read(0x6030), Is.EqualTo(0x66));
        Assert.That(console.Read(0x7020), Is.EqualTo(0x37));
    }
}
