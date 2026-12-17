using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mapper57LaunchTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void mapper57_should_read_parallel_switches_and_targets_loaded_from_character_rom()
    {
        // Arrange
        var image = Image(57, 8, 16);
        byte[] copy = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x85, 0, 0xA9, 0x15, 0x85, 1, 0x20, 0x40, 0xFF,
            0x20, 0xE0, 7, 0xA4, 0x33, 0xB1, 8, 0xAA, 0xBD, 0x20, 3, 0x8D, 1, 3, 0xBD, 0x30, 3, 0x8D, 6, 3,
            0x8A, 0x0A, 0xAA, 0xBD, 0x40, 3, 0x8D, 11, 3, 0xBD, 0x41, 3, 0x8D, 12, 3];
        copy.CopyTo(image, 16 + 0x3E80);
        var graphics = 16 + 131072 + 6 * 8192 + 0x1500;
        image.AsSpan(graphics, 96).Fill(0xFF);
        new byte[] { 0xA9, 0, 0x8D, 0, 0x88, 0xA9, 0, 0x8D, 0, 0x80, 0x4C, 0, 0xC0 }.CopyTo(image, graphics);
        new byte[] { 0x2A, 0x98 }.CopyTo(image, graphics + 0x20);
        new byte[] { 0x80, 0x40 }.CopyTo(image, graphics + 0x30);
        new byte[] { 0x10, 0xC0, 0x0D, 0x80 }.CopyTo(image, graphics + 0x40);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC010, 0x800D }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 16, 64 }));
    }

    private byte[] IndirectHandlers()
    {
        var image = Image(57, 8, 16);
        byte[] selector = [0xA5, 0x70, 0xC9, 2, 0x90, 5, 0x38, 0xE9, 2, 0xD0, 0xF9, 0x0A, 0xAA,
            0xBD, 0, 0xCA, 0x85, 0, 0xBD, 1, 0xCA, 0x85, 1, 0xA5, 0x71, 0x0A, 0x0A, 0xA8, 0xB1, 0,
            0x8D, 0xF2, 4, 0xC8, 0xB1, 0, 0x8D, 0xF0, 4, 0xC8, 0xB1, 0, 0x8D, 0xF1, 4, 0xC8, 0xB1, 0,
            0x8D, 0xF3, 4, 0xAD, 0x80, 0xD2, 0x85, 2, 0xAD, 0x81, 0xD2, 0x85, 3, 0xAD, 0xF0, 4, 0x0A, 0xA8];
        selector.CopyTo(image, 16 + 0x564);
        new byte[] { 0, 0xCB, 9, 0xCB }.CopyTo(image, 16 + 0xA00);
        new byte[] { 0, 1, 0, 0, 0, 2, 0, 0, 0xFF, 0, 2, 0, 0, 0, 1, 4, 0 }.CopyTo(image, 16 + 0xB00);
        new byte[] { 0x82, 0xD2, 0, 0, 0x60, 0xC7, 0x80, 0xC7 }.CopyTo(image, 16 + 0x1280);
        new byte[] { 0xA9, 0x90, 0x8D, 0, 0x88, 0xA9, 0x40, 0x8D, 0, 0x80, 0x6C, 0xFE, 0xFF }.CopyTo(image, 16 + 0x760);
        new byte[] { 0xA9, 0x66, 0x8D, 0, 0x88, 0xA9, 0x80, 0x8D, 0, 0x80, 0x4C, 5, 0xC0 }.CopyTo(image, 16 + 0x780);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 6 * 16384 - 2), 0x9234);
        return image;
    }

    [Test]
    public void mapper57_should_preserve_inner_character_banking_through_the_program_data_table()
    {
        // Arrange
        var image = IndirectHandlers();
        var source = 16 + 4 * 16384;
        new byte[] { 0x40, 0x41, 0x42, 0x43 }.CopyTo(image, source);
        new byte[] { 0x29, 3, 0x85, 0x22, 0xAA, 0xBD, 0, 0x80, 0x8D, 0, 0x80, 0x60 }.CopyTo(image, source + 0x120);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(3));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(game.CharacterRom.Span[0], Is.EqualTo(64));
        Assert.That(game.CharacterRom.Span[24576], Is.EqualTo(88));
    }

    [Test]
    public void mapper57_should_use_active_indirect_handlers_and_fold_duplicate_links()
    {
        // Arrange
        var image = IndirectHandlers();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9234, 0xC005 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 6 }));
    }


    [Test]
    public void mapper57_should_keep_options_from_the_paged_directory_and_replay_the_selected_write()
    {
        // Arrange
        var image = Image(57, 8, 8);
        var menu = 16 + 16384;
        new byte[] { 0xA5, 0xBA, 0x85, 0x97, 0xA5, 0x32, 0x0A, 0x26, 0x97, 0x18, 0x69, 0x8E, 0x85, 0x96,
            0xA9, 0xDC, 0x65, 0x97, 0x85, 0x97, 0x60 }.CopyTo(image, menu + 0x17B2);
        new byte[] { 0xAD, 0, 0x60, 0x29, 3, 0x0A, 0x0A, 0x0A, 0xAA, 0x60, 0, 1, 3 }.CopyTo(image, menu + 0x15E8);
        new byte[] { 0xD8, 0x50 }.CopyTo(image, menu + 0x1C90);
        new byte[] { 2, 1, 0, 1, 0, 0, 0, 0, 3, 1, 0, 1, 0, 0, 0, 0, 0, 2, 0, 2 }.CopyTo(image, menu + 0x1850);
        new byte[] { 0xA0, 1, 0xB1, 0xC5, 0x85, 0xC9, 0x18, 0xA2, 3, 6, 0xC9, 0x26, 0xCA, 0xCA, 0xD0, 0xF9,
            0x18, 0xA9, 0xDE, 0x65, 0xC9, 0x85, 0, 0xA9, 0xD4, 0x65, 0xCA, 0x85, 1, 0x20, 0x5A, 0xD3 }
            .CopyTo(image, menu + 0x12C2);
        new byte[] { 0xB8, 1, 0, 4, 0x80, 0x20, 0xC5, 1, 0x1A, 0, 0, 0x29, 0x80, 0x20, 0xE0, 2 }
            .CopyTo(image, menu + 0x14E6);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x7000, 0x7000 }));
        Assert.That(games.Select(game => game.Trainer.Span[1]), Is.EqualTo(new[] { 2, 3, 0 }));
        Assert.That(games[2].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0, 0x8D, 0x1A, 0, 0x4C, 0x20, 0xE0 }));
    }
}
