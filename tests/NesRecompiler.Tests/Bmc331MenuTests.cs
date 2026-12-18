using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Bmc331MenuTests : BoardFixture
{
    [Test]
    public void bmc331_should_keep_group_banks_and_isolate_fixed_programs_in_cursor_order()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 331, 331, 331 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 32768, 32768 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 8, 12 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 71, 0, 0 }));
        Assert.That(games.All(game => game.ResetVector == 0x7000), Is.True);
        Assert.That(games[0].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 0xF6, 0x8D, 0xFF, 0xAF]),
            Is.GreaterThanOrEqualTo(0));
        Assert.That(games[0].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0x4C, 0x10, 0xEE]), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0x4C, 0x21, 0x80]), Is.GreaterThan(0));
        Assert.That(games[2].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 0xCE, 0x8D, 0xFF, 0xDF, 0x4C, 0x53, 0xEA]),
            Is.GreaterThan(0));
    }

    [Test]
    public void bmc331_should_require_the_selection_count_to_match_the_pointer_table()
    {
        // Arrange
        var image = Menu();
        image[16 + 7 * 16384 + 0x21] = 5;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Menu()
    {
        var image = Image(331, 32, 64);
        var source = 16 + 7 * 16384;
        byte[] reset = [0x78, 0xD8, 0xA9, 0, 0x8D, 0xFF, 0xEF, 0xA9, 0xF6, 0x8D, 0xFF, 0xAF,
            0xA9, 0xFE, 0x8D, 0xFF, 0xDF];
        reset.CopyTo(image, source);
        new byte[] { 0xA9, 3, 0x85, 0x32, 0xA9, 0, 0x85, 0x33 }.CopyTo(image, source + 0x20);
        byte[] copy = [0x8A, 0x0A, 0xAA, 0xBD, 0, 0xC2, 0x85, 0, 0xE8, 0xBD, 0, 0xC2, 0x85, 1,
            0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 24, 0x90, 0xF6, 0x4C, 0, 4];
        copy.CopyTo(image, source + 0x80);
        byte[] launches = [6, 0xC2, 14, 0xC2, 30, 0xC2,
            0xA9, 2, 0x8D, 0xFF, 0xEF, 0x6C, 0xFC, 0xFF,
            0xA9, 8, 0x8D, 0xFF, 0xEF, 0xA9, 4, 0x8D, 0xFF, 0xBF, 0x8D, 0xFF, 0xDF, 0x6C, 0xFC, 0xFF,
            0xA9, 8, 0x8D, 0xFF, 0xEF, 0xA9, 0xC6, 0x8D, 0xFF, 0xBF, 0xA9, 0xCE, 0x8D, 0xFF, 0xDF, 0x4C, 0x53, 0xEA];
        launches.CopyTo(image, source + 0x200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 131072 - 4), 0xC000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 393216 - 4), 0xEE10);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 98304 - 4), 0x8021);
        image[16 + 524288 + 262144] = 71;
        return image;
    }
}
