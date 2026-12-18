using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RealtecMenuTests : BoardFixture
{
    [Test]
    public void realtec_should_apply_the_cursor_limit_before_choosing_direct_and_shared_games()
    {
        // Arrange
        var image = Menu(432, 4);
        var legacy = Menu(205, 0);

        // Act
        var games = Games(image);
        var old = Games(legacy);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 4, 4, 4 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0xE020, 0xE030, 0x7000 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32, 48, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 11, 19, 0 }));
        Assert.That(games[0].Trainer.Span[..7].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0, 0x85, 0x2B, 0x4C, 7, 0xE2 }));
        Assert.That(games[3].Trainer.Span[1], Is.EqualTo(1));
        Assert.That(old.Select(game => game.ResetVector), Is.EqualTo(games.Select(game => game.ResetVector)));
    }

    [Test]
    public void realtec_should_honor_a_shorter_directory_and_reject_unrelated_launchers()
    {
        // Arrange
        var image = Menu(432, 0);
        var source = 16 + 524288 + 253 * 1024;
        image[source + 0x36C] = 2;
        image[source + 0x36D] = 3;
        var broken = image.ToArray();
        broken[source + 0x4A] = 0;
        var missing = image.ToArray();
        missing[16 + 0x3F000 + 20] = 1;

        // Act
        var games = Games(image);
        var invalid = Games(broken);
        var absent = Games(missing);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0xE020, 0xE030 }));
        Assert.That(invalid, Is.Empty);
        Assert.That(absent, Is.Empty);
    }

    private byte[] Menu(int mapper, int submapper)
    {
        var image = Image(mapper, 32, 64, submapper);
        byte[] copy = [0xA9, 0, 0x8D, 0, 0x80, 0xA9, 0xF2, 0x8D, 1, 0x80,
            0xA9, 1, 0x8D, 0, 0x80, 0xA9, 0xFC, 0x8D, 1, 0x80,
            0xA9, 0, 0x85, 0, 0xA9, 3, 0x85, 1, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xA9, 12, 0x8D, 6, 0x20, 0xA0, 0, 0x8C, 6, 0x20,
            0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 0, 0xC8, 0xD0, 0xF8];
        copy.CopyTo(image, 16 + 0x3F000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 393216 - 4), 0xE020);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 524288 - 4), 0xE030);
        image[16 + 524288 + 262144] = 11;
        image[16 + 524288 + 393216] = 19;
        var source = 16 + 524288 + 253 * 1024;
        byte[] launch = [0xA9, 0, 0x8D, 0xF2, 1, 0xA9, 0x9E, 0x8D, 0xA1, 0x68, 0x6C, 0xFC, 0xFF];
        launch.CopyTo(image, source + 0x40);
        launch[6] = 0x9F;
        launch.CopyTo(image, source + 0x50);
        byte[] choice = [0xA9, 0, 0x85, 0x2B, 0x4C, 0xD4, 3];
        choice.CopyTo(image, source + 0x60);
        choice[1] = 1;
        choice.CopyTo(image, source + 0x68);
        new byte[] { 0xA9, 0x80, 0x8D, 1, 0x60, 0x4C, 7, 0xE2 }.CopyTo(image, source + 0xD4);
        new byte[] { 3, 0x60, 3, 0x40, 3, 0x50, 3, 0x68 }.CopyTo(image, source + 0xE0);
        byte[] lookup = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0xE0, 3, 0x85, 1, 0xC8, 0xB9, 0xE0, 3,
            0x85, 0, 0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        lookup.CopyTo(image, source + 0x150);
        byte[] count = [0xA0, 0, 0xA2, 1, 0x8E, 0, 0x68, 0xAD, 0xD0, 0xFF, 0x8C, 0, 0x68,
            0xC9, 0xB1, 0xD0, 1, 0xC8, 0x98, 0x0A, 0x0A, 0x18, 0x20, 0x70, 6, 0xB9, 0x67, 6,
            0x95, 0x3B, 0xCA, 0x88, 0xD0, 0xF7];
        count.CopyTo(image, source + 0x340);
        new byte[] { 2, 3, 0x88, 0x9A, 3, 4, 0x88, 0x9B, 0x69, 4, 0xA8, 0xA2, 4, 0x60 }
            .CopyTo(image, source + 0x368);
        image[16 + 0x3FFD0] = 0xB1;
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
