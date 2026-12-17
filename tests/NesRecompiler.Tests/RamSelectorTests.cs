using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RamSelectorTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(201, 8, 4);
        byte[] code = [0xA5, 0x33, 0xC9, 1, 0xD0, 4, 0xA9, 0xFF, 0x85, 0x33, 0xE6, 0x33, 0x18, 0x90, 0xE4,
            0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0, 0xAF, 0x85, 1, 0xC8, 0xB9, 0, 0xAF, 0x85, 0,
            0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 0x14, 0x90, 0xF6];
        code.CopyTo(image, 16 + 0x3103);
        new byte[] { 0x9F, 0xFA, 0xA0, 0x12 }.CopyTo(image, 16 + 0x2F00);
        return image;
    }

    [Test]
    public void mapper201_should_follow_big_endian_targets_and_replay_the_option_after_switching()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 7, 0x8D, 0x87, 0xFB, 0xA9, 0, 0xEA, 0xEA, 0xEA, 0x4C, 0xCD, 0x9A }.CopyTo(image, 16 + 0x1FFA);
        new byte[] { 0xA9, 5, 0x8D, 0x85, 0xFB, 0xA9, 3, 0x8D, 0x80, 1, 0x4C, 0xE3, 0x93 }.CopyTo(image, 16 + 0x2012);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9ACD, 0x7000 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 12, 4 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 24, 8 }));
        Assert.That(games[1].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 3, 0x8D, 0x80, 1, 0x4C, 0xE3, 0x93 }));
    }

    [Test]
    public void mapper201_should_seed_the_selected_row_of_settings_before_entering_a_variant()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 1, 0x20, 0x40, 0xBE, 0xA9, 8, 0x8D, 0x68, 0xAF, 0x4C, 0, 0xC0 }.CopyTo(image, 16 + 0x1FFA);
        new byte[] { 0xA9, 2, 0x20, 0x40, 0xBE, 0xA9, 8, 0x8D, 0x68, 0xAF, 0x4C, 0, 0xC0 }.CopyTo(image, 16 + 0x2012);
        new byte[] { 0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 7, 0xB9, 0x4F, 0xBE, 0x95, 0x73, 0x88, 0xCA, 0x10, 0xF7, 0x60 }
            .CopyTo(image, 16 + 0x3E40);
        image[16 + 0x3E50] = 0x53;
        image[16 + 0x3E58] = 0x96;

        // Act
        var games = new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.Trainer.Span[1]), Is.EqualTo(new[] { 0x53, 0x96 }));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x53, 0x8D, 0x73, 0 }));
    }
}
