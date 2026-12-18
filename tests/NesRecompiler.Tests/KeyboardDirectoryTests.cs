using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class KeyboardDirectoryTests : BoardFixture
{
    [Test]
    public void keyboard_directory_should_start_each_application_after_shared_initialization()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC010, 0xC010, 0xC010 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x4200]), Is.EqualTo(new[] { 0x4C, 0x4C, 0x4C }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x4201]), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0x4202]), Is.EqualTo(new[] { 0xD1, 0xD2, 0xD3 }));
        Assert.That(games.All(game => game.CharacterRom.Length == 8192), Is.True);
        Assert.That(image[16 + 0x4200], Is.EqualTo(0xA9));
    }

    [Test]
    public void keyboard_directory_should_ignore_unrelated_input_loops_and_truncated_vectors()
    {
        // Arrange
        var image = Menu();
        var unrelated = image.ToArray();
        unrelated[16 + 0x4204] = 0x40;
        var broken = image.ToArray();
        broken[16 + 0x4221] = 1;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { unrelated, broken }.Select(data => new CartridgeSplitter().Split(data)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(rejected.All(items => items.Length == 0), Is.True);
    }

    private byte[] Menu()
    {
        var image = Image(0, 2, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0xC010);
        byte[] setup = [0xA9, 0, 0x8D, 0xFE, 0x7F, 0x8D, 1, 0x20, 0x4C, 0x50, 0xC0];
        setup.CopyTo(image, 16 + 0x4010);
        byte[] select = [0xA9, 14, 0x8D, 1, 0x20, 0x20, 0x9B, 0xAF, 0xC9, 0x31, 0x90, 0xF9, 0xC9, 0x34,
            0xB0, 0xF5, 0x29, 15, 0x0A, 0xAA, 0xBD, 0x1B, 0xC2, 0x48, 0xBD, 0x1C, 0xC2, 0x48, 0x60,
            0xD1, 0, 0xD2, 1, 0xD3, 2];
        select.CopyTo(image, 16 + 0x4200);
        return image;
    }
}
