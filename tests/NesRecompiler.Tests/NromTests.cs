using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class NromTests
{
    [Test]
    public void nrom_128_should_read_the_reset_vector_from_the_mirrored_program_bank()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400C] = 0x34;
        image.Bytes[0x400D] = 0x92;

        // Act
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(cartridge.ProgramOffset(0xFFFC), Is.EqualTo(0x3FFC));
        Assert.That(cartridge.ProgramOffset(0xFFFD), Is.EqualTo(0x3FFD));
        Assert.That(cartridge.Read(0xBFFC), Is.EqualTo(0x34));
        Assert.That(cartridge.Read(0xFFFD), Is.EqualTo(0x92));
        Assert.That(cartridge.ResetVector, Is.EqualTo(0x9234));
    }

    [Test]
    public void nrom_256_should_skip_the_trainer_and_use_the_second_bank_for_reset()
    {
        // Arrange
        var image = new NromImage(2, trainer: true);
        image.Bytes[0x420C] = 0xAA;
        image.Bytes[0x820C] = 0xCD;
        image.Bytes[0x820D] = 0xAB;

        // Act
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(cartridge.ProgramOffset(0xFFFC), Is.EqualTo(0x7FFC));
        Assert.That(cartridge.ProgramOffset(0xFFFD), Is.EqualTo(0x7FFD));
        Assert.That(cartridge.Read(0xBFFC), Is.EqualTo(0xAA));
        Assert.That(cartridge.ResetVector, Is.EqualTo(0xABCD));
    }

    [Test]
    public void cartridge_should_reject_unsupported_mapper_by_number()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[6] = 0x20;

        // Act
        Action load = () => NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(load, Throws.TypeOf<NotSupportedException>().With.Message.Contains("mapper 2"));
    }

    [Test]
    public void cartridge_should_combine_both_mapper_nibbles()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[6] = 0x91;
        image.Bytes[7] = 0xF0;

        // Act
        Action load = () => NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(load, Throws.TypeOf<NotSupportedException>().With.Message.Contains("mapper 249"));
    }

    [Test]
    public void cartridge_should_reject_nes_2_headers_before_classic_mapper_detection()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[7] = 0x28;

        // Act
        Action load = () => NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(load, Throws.TypeOf<NotSupportedException>().With.Message.Contains("NES 2.0"));
    }

    [Test]
    public void cartridge_should_report_incomplete_headers_and_invalid_signatures()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[3] = 0;

        // Act
        Action shortHeader = () => NromCartridge.FromINes(image.Bytes[..15]);
        Action badSignature = () => NromCartridge.FromINes(image.Bytes);

        // Assert
        Assert.That(shortHeader, Throws.TypeOf<InvalidDataException>().With.Message.Contains("16"));
        Assert.That(badSignature, Throws.TypeOf<InvalidDataException>().With.Message.Contains("signature"));
    }

    [Test]
    public void cartridge_should_reject_sizes_outside_nrom()
    {
        // Arrange
        var image = new NromImage(3);
        var largeGraphics = new NromImage();
        largeGraphics.Bytes[5] = 2;

        // Act
        Action program = () => NromCartridge.FromINes(image.Bytes);
        Action graphics = () => NromCartridge.FromINes(largeGraphics.Bytes);

        // Assert
        Assert.That(program, Throws.TypeOf<NotSupportedException>().With.Message.Contains("PRG"));
        Assert.That(graphics, Throws.TypeOf<NotSupportedException>().With.Message.Contains("CHR"));
    }

    [Test]
    public void cartridge_should_check_the_length_of_every_declared_section()
    {
        // Arrange
        var image = new NromImage(trainer: true);

        // Act
        Action trainer = () => NromCartridge.FromINes(image.Bytes[..527]);
        Action program = () => NromCartridge.FromINes(image.Bytes[..16911]);
        Action graphics = () => NromCartridge.FromINes(image.Bytes[..^1]);

        // Assert
        Assert.That(trainer, Throws.TypeOf<InvalidDataException>().With.Message.Contains("trainer"));
        Assert.That(program, Throws.TypeOf<InvalidDataException>().With.Message.Contains("PRG"));
        Assert.That(graphics, Throws.TypeOf<InvalidDataException>().With.Message.Contains("CHR"));
    }
}
