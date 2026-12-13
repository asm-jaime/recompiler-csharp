using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3SelectionTests
{
    private byte[] Multicart()
    {
        var image = new byte[16 + 512 + 65536 + 16384];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 4;
        image[5] = 2;
        image[6] = 0x05;
        Array.Fill(image, (byte)0x77, 16, 512 + 32768);
        Array.Fill(image, (byte)0x02, 528 + 32768, 32768);
        image[528 + 65532] = 0;
        image[528 + 65533] = 0xE0;
        Array.Fill(image, (byte)0x33, 528 + 65536 + 8192, 8192);
        return image;
    }

    [Test]
    public void selection_should_take_only_one_games_program_and_graphics_after_the_trainer()
    {
        // Arrange
        var image = Multicart();
        var original = image.ToArray();

        // Act
        var selected = new Mmc3Selection(2, 2, 1, 1).Extract(image);
        var cartridge = NromCartridge.FromINes(selected);

        // Assert
        Assert.That(image, Is.EqualTo(original));
        Assert.That(selected.Length, Is.EqualTo(16 + 32768 + 8192));
        Assert.That(cartridge.UsesMmc3, Is.True);
        Assert.That(cartridge.VerticalMirroring, Is.True);
        Assert.That(cartridge.Trainer.IsEmpty, Is.True);
        Assert.That(cartridge.Read(0x8000), Is.EqualTo(2));
        Assert.That(cartridge.ResetVector, Is.EqualTo(0xE000));
        Assert.That(cartridge.CharacterRom.ToArray(), Is.All.EqualTo(0x33));
    }

    [Test]
    public void selection_should_reject_ranges_crossing_sections_and_truncated_input()
    {
        // Arrange
        var image = Multicart();

        // Act
        Action program = () => new Mmc3Selection(3, 2, 0, 1).Extract(image);
        Action graphics = () => new Mmc3Selection(0, 2, 1, 2).Extract(image);
        Action truncated = () => new Mmc3Selection(0, 2, 0, 1).Extract(image[..^1]);

        // Assert
        Assert.That(program, Throws.TypeOf<InvalidDataException>().With.Message.Contains("PRG"));
        Assert.That(graphics, Throws.TypeOf<InvalidDataException>().With.Message.Contains("CHR"));
        Assert.That(truncated, Throws.TypeOf<InvalidDataException>().With.Message.Contains("CHR"));
    }
}
