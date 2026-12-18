using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class HesMenuTests : BoardFixture
{
    private const int Menu = 16 + 3 * 32768 + 0x3400;

    [Test]
    public void hes_should_apply_the_cursor_to_both_entry_columns_and_the_register_table()
    {
        // Arrange
        var image = Columns();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 113, 113, 113, 113 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 0, 8, 12 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 32, 0, 64, 96 }));
        Assert.That(games.All(game => game.CharacterRom.Length == 32768), Is.True);
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true, true }));
        Assert.That(games[0].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x8C, 0x8D, 0x20, 0x41, 0x4C, 16, 0x80 }));
        Assert.That(games[3].Trainer.Span[6], Is.EqualTo(64));
    }

    [Test]
    public void hes_should_read_an_indirect_vector_from_each_selected_bank()
    {
        // Arrange
        var image = Image(113, 8, 8);
        byte[] jump = [0xA5, 0x33, 0xAA, 0xBD, 0x36, 0xB4, 0x8D, 0x20, 0x41, 0x6C, 0xA0, 0xA8];
        jump.CopyTo(image, Menu + 0x23);
        new byte[] { 1, 10, 21, 30 }.CopyTo(image, Menu + 0x36);
        Cursor(image);
        for (var slot = 0; slot < 4; slot++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + slot * 32768 + 0x28A0), (ushort)(0xC001 + slot));
        }

        // Act
        var games = Games(image);
        image[16 + 0x28A1] = 0;
        var invalid = Games(image);

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 16, 32, 48 }));
        Assert.That(games.Select(game => game.Trainer.Span[6]), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(games.All(game => game.CharacterRom.Length == 16384), Is.True);
        Assert.That(invalid, Is.Empty);
    }

    [Test]
    public void hes_should_use_the_register_table_width_and_up_down_limit_for_the_ram_jump()
    {
        // Arrange
        var image = Image(113, 16, 16);
        byte[] launch = [0xA4, 0x2E, 0xBE, 0x79, 0xF4, 0xB9, 0x7F, 0xF4, 0xB9, 0, 0xF6, 0x8D, 0x24, 3,
            0xB9, 16, 0xF6, 0x8D, 0x25, 3, 0xEA, 0xB9, 0x7F, 0xF4, 0x8D, 0x20, 0x41, 0x4C, 0, 0x80];
        launch.CopyTo(image, 16 + 0x745B);
        new byte[] { 0x68, 0x24, 9, 0x74, 0x1B, 0x92 }.CopyTo(image, 16 + 0x747F);
        new byte[] { 0xA5, 0x2E, 0xC9, 5, 0x10, 0xF5, 0xE6, 0x2E }.CopyTo(image, 16 + 0x74BB);
        new byte[] { 1, 2, 3, 4, 5, 6 }.CopyTo(image, 16 + 0x7600);
        image.AsSpan(16 + 0x7610, 6).Fill(0xC0);

        // Act
        var games = Games(image);
        image[16 + 0x74BE] = 6;
        var broken = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 20, 16, 4, 24, 12, 8 }));
        Assert.That(games.Select(game => game.Trainer.Span[6]), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 32768, 32768, 8192, 32768, 8192, 8192 }));
        Assert.That(broken, Is.Empty);
    }

    [Test]
    public void hes_should_require_the_bank_write_and_cursor_bound()
    {
        // Arrange
        var image = Columns();
        var wrongStore = image.ToArray();
        wrongStore[Menu + 0x3C] = 0;
        var limit = image.ToArray();
        limit[Menu + 0xA8] = 5;
        var single = Image(113, 8, 16);

        // Act
        var games = Games(image);
        var wrong = new[] { wrongStore, limit, single }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(wrong.All(group => group.Length == 0), Is.True);
    }

    [Test]
    public void hes_should_ignore_the_unwired_program_line_on_four_bank_boards()
    {
        // Arrange
        var image = Columns();
        image[Menu + 0x42] = 0x2C;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 0, 8, 12 }));
        Assert.That(games[0].Trainer.Span[1], Is.EqualTo(0x2C));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(32));
    }

    private byte[] Columns()
    {
        var image = Image(113, 8, 16);
        byte[] columns = [0xA5, 0x33, 0xAA, 0xBD, 0x46, 0xB4, 0x8D, 0x39, 4, 0xBD, 0x4A, 0xB4,
            0x8D, 0x3A, 4, 0xBD, 0x42, 0xB4, 0x8D, 0x20, 0x41, 0x4C, 0, 0xC0];
        columns.CopyTo(image, Menu + 0x29);
        new byte[] { 0x8C, 0, 0xD0, 0xDC, 16, 32, 48, 64, 0x80, 0x80, 0x80, 0x80 }.CopyTo(image, Menu + 0x42);
        Cursor(image);
        return image;
    }

    private void Cursor(byte[] image)
    {
        new byte[] { 0xA9, 4, 0x85, 0x32, 0x20, 7, 0xB6, 0x4C, 0, 4 }.CopyTo(image, Menu + 0xA7);
        new byte[] { 0xE6, 0x33, 0xA5, 0x33, 0xC5, 0x32, 0x90, 4, 0xA9, 0, 0x85, 0x33 }.CopyTo(image, Menu + 0x1E6);
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
