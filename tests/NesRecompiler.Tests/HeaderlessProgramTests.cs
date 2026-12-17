using System.Security.Cryptography;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class HeaderlessProgramTests
{
    private byte[] Program()
    {
        var image = new byte[16384];
        new byte[] { 0x78, 0xD8, 0xA2, 0, 0x8E, 0, 0x20, 0x8E, 1, 0x20, 0xAD, 2, 0x20, 0x10, 0xFB }
            .CopyTo(image, 0x362);
        new byte[] { 0x11, 0xD0, 0x62, 0xC3, 0xF1, 0xFF }.CopyTo(image, image.Length - 6);
        return image;
    }

    [Test]
    public void image_loader_should_recognize_an_unheadered_program_from_vectors_and_ppu_initialization()
    {
        // Arrange
        var image = Program();

        // Act
        var cartridge = NromCartridge.FromImage(image, null);

        // Assert
        Assert.That(cartridge.MapperNumber, Is.Zero);
        Assert.That(cartridge.ResetVector, Is.EqualTo(0xC362));
        Assert.That(cartridge.CharacterRamSize, Is.EqualTo(8192));
        Assert.That(cartridge.ProgramRom.ToArray(), Is.EqualTo(image));
        Assert.That(cartridge.ImageSha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(image))));
    }

    [Test]
    public void image_loader_should_reject_a_headerless_block_with_only_plausible_vectors()
    {
        // Arrange
        var image = Program();
        image[0x362] = 2;

        // Act
        Action load = () => NromCartridge.FromImage(image, null);

        // Assert
        Assert.That(load, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void image_loader_should_reject_headerless_data_with_an_invalid_interrupt_vector()
    {
        // Arrange
        var image = Program();
        image[^1] = 3;

        // Act
        Action load = () => NromCartridge.FromImage(image, null);

        // Assert
        Assert.That(load, Throws.TypeOf<InvalidDataException>());
    }
}
