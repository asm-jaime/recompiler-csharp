using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SerialProgramTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private void Register(byte[] image, int position, byte high, bool trailingShift = false)
    {
        for (var bit = 0; bit < 5; bit++)
        {
            new byte[] { 0x8D, 0, high, 0x4A }.CopyTo(image, position + bit * 4);
        }
        if (!trailingShift)
        {
            image[position + 19] = 0x60;
        }
    }

    [Test]
    public void gxrom_should_resolve_the_selector_copied_to_ram_and_skip_the_startup_switch()
    {
        // Arrange
        var image = Image(66, 4, 2);
        var data = 16 + 32768;
        new byte[] { 0x78, 0xA9, 0x11, 0x8D, 2, 0x80, 0x4C, 0, 0x80 }.CopyTo(image, 16);
        byte[] code = [0xA2, 0, 0xBD, 0x1C, 0x84, 0x9D, 0, 3, 0xE8, 0xD0, 0xF7, 0x60,
            0xBD, 0, 0xBF, 0x9D, 0, 0xBF, 0x60, 0xA5, 0x45, 0x29, 1, 0xD0, 8,
            0xA2, 0, 0x20, 0, 3, 0x4C, 10, 0x80, 0xA2, 3, 0x20, 0, 3, 0x4C, 0, 0xC0];
        code.CopyTo(image, data + 0x410);
        new byte[] { 0, 1, 16, 17 }.CopyTo(image, data + 0x3F00);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0x8000);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x800A, 0xC000 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 8 }));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(4));
    }

    [Test]
    public void mmc1_should_follow_three_paths_through_serial_register_writers_in_ram()
    {
        // Arrange
        var image = Image(1, 8, 8);
        var data = 16 + 7 * 16384;
        byte[] copy = [0xA2, 0, 0xBD, 0x25, 0xE2, 0x9D, 0, 3, 0xE8, 0xD0, 0xF7, 0x60];
        copy.CopyTo(image, data + 0x2219);
        Register(image, data + 0x2225, 0xE0);
        Register(image, data + 0x2239, 0x80);
        Register(image, data + 0x224D, 0xA0);
        Register(image, data + 0x2261, 0xC0);
        byte[] choices = [0xA5, 0x45, 0xC9, 1, 0xF0, 0x16, 0xC9, 2, 0xF0, 0x24,
            0xA9, 2, 0x20, 20, 3, 0xA9, 8, 0x20, 40, 3, 0xA9, 2, 0x20, 0, 3, 0x4C, 0, 0x80,
            0xA9, 2, 0x20, 20, 3, 0xA9, 10, 0x20, 40, 3, 0xA9, 4, 0x20, 0, 3, 0x4C, 0, 0xC0,
            0xA9, 3, 0x20, 20, 3, 0xA9, 0, 0x20, 0, 3, 0x4C, 0, 0xC0];
        choices.CopyTo(image, data + 0x2275);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0xC000, 0xC000 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 8, 0 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 32, 40, 0 }));
    }

    private byte[] SerialColumns()
    {
        var image = Image(1, 32, 0);
        var menu = 16 + 15 * 16384;
        var program = image.AsSpan(16);
        BinaryPrimitives.WriteUInt16LittleEndian(program[(32768 - 4)..], 0xC001);
        BinaryPrimitives.WriteUInt16LittleEndian(program[(9 * 32768 - 4)..], 0xA002);
        byte[] columns = [8, 9, 0x80, 0xA0, 0, 0, 0, 16, 2, 3];
        columns.CopyTo(image, menu + 0x700);
        byte[] selector = [0xA4, 4, 0xB9, 0, 0xC7, 0x85, 10, 0xA9, 0, 0x85, 11, 0xB9, 2, 0xC7,
            0x85, 12, 0xB9, 4, 0xC7, 0x0A, 0x85, 13, 0xB9, 6, 0xC7, 0x85, 14, 0xB9, 8, 0xC7,
            0x85, 15, 0xA9, 16];
        selector.CopyTo(image, menu + 0x900);
        Register(image, menu + 0x922, 0xA0, true);
        new byte[] { 0xA5, 10 }.CopyTo(image, menu + 0x936);
        Register(image, menu + 0x938, 0xE0, true);
        new byte[] { 0xA5, 15 }.CopyTo(image, menu + 0x980);
        Register(image, menu + 0x982, 0x80, true);
        new byte[] { 0xA5, 14 }.CopyTo(image, menu + 0x996);
        Register(image, menu + 0x998, 0xA0, true);
        new byte[] { 0xA5, 13 }.CopyTo(image, menu + 0x9AC);
        Register(image, menu + 0x9AE, 0xE0, true);
        new byte[] { 0x6C, 0xFC, 0xFF }.CopyTo(image, menu + 0x9C2);
        return image;
    }

    [Test]
    public void mmc1_should_enable_the_keyboard_only_for_columns_that_scan_its_rows()
    {
        // Arrange
        var image = SerialColumns();
        new byte[] { 0xA9, 5, 0x8D, 0x16, 0x40, 0xA9, 4, 0x8D, 0x16, 0x40, 0xAD, 0x17, 0x40, 0x4A,
            0x29, 15, 0xA9, 6, 0x8D, 0x16, 0x40, 0xAD, 0x17, 0x40, 0x2A, 0x2A, 0x2A, 0x29, 0xF0 }
            .CopyTo(image, 16 + 0x610);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.HasSuborKeyboard), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void mmc1_should_resolve_parallel_prg_and_pattern_columns_across_the_outer_chip()
    {
        // Arrange
        var image = SerialColumns();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC001, 0xA002 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 48, 51 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    private byte[] SerialRows()
    {
        var image = Image(1, 16, 0);
        var menu = 16 + 14 * 16384;
        new byte[] { 10, 255, 255, 255, 2, 0x1A, 9, 0xE8, 12, 255, 255, 255, 2, 0x1C, 0, 0xC0,
            42, 255, 255, 255, 3, 0x18, 0x70, 0xC0, 10, 255, 255, 255, 15, 7, 0x40, 0xE4 }.CopyTo(image, menu);
        byte[] ram = [0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20, 0x8C, 6, 0x20, 0x8C, 6, 0x20,
            0xA9, 15, 0x20, 0x46, 3, 0xAD, 0xF8, 7, 0x29, 15, 9, 16, 0x20, 0x5A, 3,
            0xAD, 0xF8, 7, 0x29, 32, 9, 0x80, 0x85, 1, 0x84, 0, 0xA2, 32, 0xB1, 0, 0x8D, 7, 0x20,
            0xC8, 0xD0, 0xF8, 0xE6, 1, 0xCA, 0xD0, 0xF3, 0xAD, 0xFC, 7, 0x20, 0x46, 3, 0xAD, 0xFD, 7,
            0x20, 0x5A, 3, 0x6C, 0xFE, 7];
        ram.CopyTo(image, menu + 0x50);
        Register(image, menu + 0x96, 0x80);
        Register(image, menu + 0xAA, 0xE0);
        byte[] selection = [0xA5, 17, 0xC9, 4, 0x90, 4, 0xA9, 0, 0x85, 17, 0xA5, 17, 0x0A, 0x0A, 0x0A, 0xA8,
            0xA2, 0, 0xB9, 0, 0xC0, 0xC8, 0x9D, 0xF8, 7, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x4C, 0, 3];
        selection.CopyTo(image, menu + 0x1E0);
        return image;
    }

    [Test]
    public void mmc1_should_keep_the_switched_program_when_a_row_calls_its_own_serial_writer()
    {
        // Arrange
        var image = SerialRows();
        var last = 16 + 15 * 16384;
        new byte[] { 0xA9, 0, 0x85, 0xF4, 0xA9, 5, 0x20, 0xAC, 0xFF }.CopyTo(image, last + 0x2440);
        Register(image, last + 0x3FAC, 0xE0);
        image.AsSpan(last, 16384).CopyTo(image.AsSpan(16 + 7 * 16384));

        // Act
        var game = Games(image)[3];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(1));
        Assert.That(game.ResetVector, Is.EqualTo(0xE440));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(game.ProgramRom.Span[5 * 16384], Is.EqualTo(10));
    }

    [Test]
    public void mmc1_should_keep_battery_storage_when_splitting_a_board_with_serial_rows()
    {
        // Arrange
        var image = SerialRows();
        image[6] |= 2;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games.All(game => (game[6] & 2) != 0), Is.True);
    }

    [Test]
    public void mmc1_should_read_the_eight_byte_rows_copied_to_the_end_of_internal_ram()
    {
        // Arrange
        var image = SerialRows();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE809, 0xC000, 0xC070, 0xE440 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 20, 24, 16, 14 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 20, 24, 21, 20 }));
    }
}
