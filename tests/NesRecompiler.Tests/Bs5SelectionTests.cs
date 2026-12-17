using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Bs5SelectionTests : BoardFixture
{
    private byte[] Collection()
    {
        var image = Image(286, 8, 16);
        var last = 16 + 15 * 8192;
        byte[] read = [0xA5, 0x60, 0x85, 0xE4, 0xA9, 0, 0x85, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26,
            0xE5, 0xA9, 0x40, 0x18, 0x65, 0xE4, 0x85, 6, 0xA9, 0xFC, 0x65, 0xE5, 0x85, 7, 0xA0, 0,
            0xB1, 6, 0x85, 0x80, 0xC8, 0xB1, 6, 0x85, 0x81, 0xC8, 0xB1, 6, 0x85, 0x82, 0xC8, 0xB1, 6, 0x85, 0x83];
        byte[] run = [0xA5, 0x80, 0xAA, 0x9D, 0, 0xC0, 0xA5, 0x81, 0xAA, 0x9D, 0, 0x80, 0xE8, 0x9D, 0, 0x84,
            0xE8, 0x9D, 0, 0x88, 0xE8, 0x9D, 0, 0x8C, 0xC8, 0xA5, 0x82, 0xAA, 0x9D, 0xF0, 0xA4,
            0x9D, 0xF0, 0xAC, 0xCA, 0x9D, 0xF0, 0xA8, 0xAD, 0xFC, 0xBF, 0x85, 0xDB, 0xAD, 0xFD,
            0xBF, 0x85, 0xDC, 0xA5, 0x83, 0xAA, 0x9D, 0xF0, 0xA0, 0xE8, 0x9D, 0xF0, 0xA4, 0x4C, 0, 0];
        read.CopyTo(image, last + 0x100);
        run.CopyTo(image, last + 0x170);
        new byte[] { 0xA5, 0x5D, 0x18, 0x69, 1, 0xCD, 0xF4, 0xFF, 0xD0, 0x1A }.CopyTo(image, last + 0x300);
        new byte[] { 0, 16, 8, 0, 0, 8, 14, 13, 1, 4, 12, 11, 0, 0, 10, 9 }.CopyTo(image, last + 0x1C40);
        image[last + 0x1FF4] = 4;
        for (var page = 8; page <= 14; page += 2)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + (page + 1) * 8192 - 4),
                (ushort)(0xE000 + page));
        }
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void bs5_should_use_the_modulus_of_the_game_index_before_the_screen_row_limit()
    {
        // Arrange
        var image = Collection();
        var last = 16 + 15 * 8192;
        new byte[] { 0xA5, 0xF7, 0x18, 0x65, 0xF6, 0xCD, 0xF2, 0xFF, 0x90, 3,
            0xED, 0xF2, 0xFF, 0x85, 0xF7 }.CopyTo(image, last + 0x480);
        image[last + 0x1FF2] = 4;
        image[last + 0x1FF4] = 8;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
    }

    [Test]
    public void bs5_should_follow_the_four_column_table_and_preserve_the_selected_windows()
    {
        // Arrange
        var image = Collection();

        // Act
        var games = Games(image);
        var console = DendyConsole.PowerOn(games[2]);

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games.Skip(1).Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE00E, 0xE00C, 0xE00A }));
        Assert.That(games.Skip(1).Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 16, 8, 0 }));
        Assert.That(console.Read(0x8000), Is.EqualTo(11));
        Assert.That(console.Read(0xA000), Is.EqualTo(12));
        Assert.That(console.Read(0xC000), Is.EqualTo(11));
        Assert.That(console.Read(0xE000), Is.EqualTo(12));
    }

    [Test]
    public void bs5_should_keep_the_banked_game_separate_from_the_three_fixed_pairs()
    {
        // Arrange
        var image = Collection();

        // Act
        var game = Games(image)[0];
        var console = DendyConsole.PowerOn(game);
        console.Write(0xA0F4, 0);
        console.Write(0xACF8, 0);

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(286));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(10 * 8192));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.Trainer.Span.IndexOf(new byte[] { 0x4C, 8, 0xE0 }), Is.GreaterThan(0));
        Assert.That(console.Read(0x8000), Is.EqualTo(4));
        Assert.That(console.Read(0xE000), Is.EqualTo(8));
    }
}
