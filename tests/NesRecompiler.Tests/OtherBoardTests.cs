using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OtherBoardTests : BoardFixture
{
    [Test]
    public void mmc1a_should_ignore_ram_disable_from_the_program_register()
    {
        // Arrange
        var console = Start(155, 8, 4);

        // Act
        console.Write(0x6000, 0xA5);
        for (var bit = 0; bit < 5; bit++)
        {
            console.Write(0xE000, (byte)((19 >> bit) & 1));
            console.Read(0);
        }

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(0xA5));
    }

    [Test]
    public void datach_should_bank_program_without_changing_the_fixed_upper_rom()
    {
        // Arrange
        var console = Start(157, 16, 0);

        // Act
        console.Write(0x8008, 7);
        console.Write(0x8009, 1);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 14, 15, 30, 31 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void rambo_158_should_select_nametables_using_character_registers()
    {
        // Arrange
        var console = Start(158, 8, 16);

        // Act
        console.Write(0x8000, 0);
        console.Write(0x8001, 128);
        console.Write(0x8000, 1);
        console.Write(0x8001, 4);
        console.Write(0xA000, 0);

        // Assert
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_169_multicart_should_honor_legacy_mapper_15_selection()
    {
        // Arrange
        var console = Start(169, 64, 0);

        // Act
        console.Write(0x8001, 10);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 20, 21, 30, 31 }));
    }

    [Test]
    public void namco_175_should_gate_program_ram_and_honor_hardwired_mirroring()
    {
        // Arrange
        var image = Image(210, 16, 16, 1);
        image[10] = 7;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        console.Write(0xC000, 1);
        console.Write(0x6000, 0x35);
        console.Write(0xC000, 0);
        console.Write(0x6000, 0x73);
        console.Write(0xC000, 1);
        console.Write(0xE000, 0x43);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 3, 1, 30, 31 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(0x35));
    }

    [Test]
    public void namco_340_should_select_three_program_pages_and_dynamic_mirroring()
    {
        // Arrange
        var console = Start(210, 16, 16, 2);

        // Act
        console.Write(0x8000, 34);
        console.Write(0xE000, 0x45);
        console.Write(0xE800, 7);
        console.Write(0xF000, 3);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 7, 3, 31 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(34));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void onebus_should_support_native_and_mmc3_program_selection()
    {
        // Arrange
        var console = Start(256, 64, 0);

        // Act
        console.Write(0x410B, 1);
        console.Write(0x410A, 32);
        console.Write(0x4107, 9);
        console.Write(0x4108, 7);
        var native = Banks(console);
        console.Write(0x8000, 6);
        console.Write(0x8001, 3);

        // Assert
        Assert.That(native, Is.EqualTo(new[] { 41, 39, 62, 63 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 35, 39, 62, 63 }));
    }

    [Test]
    public void jy_281_should_restrict_program_to_the_selected_outer_block()
    {
        // Arrange
        var console = Start(281, 32, 64);

        // Act
        console.Write(0xD000, 2);
        console.Write(0x8000, 5);
        var lower = Banks(console);
        console.Write(0xD003, 1);

        // Assert
        Assert.That(lower, Is.EqualTo(new[] { 5, 0, 0, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 37, 32, 32, 63 }));
    }

    [Test]
    public void sa005a_should_use_address_bit_three_for_vertical_mirroring()
    {
        // Arrange
        var console = Start(338, 4, 4, 1);

        // Act
        console.Write(0x800B, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 6, 7 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(24));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void block_355_should_approximate_the_external_irq_pulse_after_a_trigger()
    {
        // Arrange
        var console = Start(355, 2, 0);

        // Act
        console.Write(0x4E00, 18);
        Run(console, 16);
        var pulse = console.IrqAsserted;
        Run(console, 1);

        // Assert
        Assert.That(pulse, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mapper_520_should_take_the_outer_program_bit_from_the_active_character_page()
    {
        // Arrange
        var console = Start(520, 32, 0);

        // Act
        console.Write(0x8000, 5);
        console.Write(0xB000, 8);
        Video(console, 0);
        var upper = Banks(console);
        Video(console, 0x0400);

        // Assert
        Assert.That(upper, Is.EqualTo(new[] { 37, 32, 62, 63 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 0, 30, 31 }));
    }

    [Test]
    public void yc0309_should_swap_low_bits_during_writes_only_and_force_bank_three_on_reset()
    {
        // Arrange
        var console = Start(558, 64, 0);

        // Act
        var initial = Banks(console);
        console.Write(0x5000, 1);
        console.Write(0x5300, 5);
        var swapped = Banks(console);
        console.Write(0x5100, 1);
        console.Write(0x5000, 1);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(swapped, Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 68, 69, 70, 71 }));
    }
}
