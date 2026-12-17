using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Fk23cTableTests : BoardFixture
{
    [Test]
    public void fk23c_should_resolve_registers_and_parameters_from_separate_ram_pages()
    {
        // Arrange
        var image = Image(176, 32, 64);
        for (var index = 1; index <= 4; index++)
        {
            Word(image, index * 131072 - 4, 0xE500 + index);
        }
        var offset = 16 + 0x3600;
        byte[] loader = [0xA9, 0, 0x8D, 0xF0, 0x50, 0xA9, 0, 0x8D, 0xF1, 0x50,
            0xA9, 0, 0x8D, 0xF2, 0x50, 0x6C, 0xFC, 0xFF];
        byte[] copy = [0x20, 0, 7, 0xA5, 0x33, 0xA8, 0xB9, 0xC0, 7, 0x8D, 6, 3,
            0xB9, 0xD0, 7, 0x8D, 11, 3, 0x20, 32, 7, 0x4C, 0, 3];
        byte[] mode = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA5, 0x33, 0xA8,
            0xB9, 0xA0, 7, 0x8D, 0, 0xA0, 0xB9, 0xB0, 7, 0x8D, 1, 3, 0x60];
        byte[] setup = [0xA5, 0x33, 0xC9, 1, 0xD0, 8, 0xA9, 2, 0x8D, 0xFE, 5, 0x4C, 0x37, 7,
            0xC9, 2, 0xD0, 20, 0xA9, 0, 0x8D, 0xFE, 5, 0xA9, 0x4C, 0x8D, 15, 3,
            0xA9, 0, 0x8D, 16, 3, 0xA9, 0xC0, 0x8D, 17, 3, 0x60];
        loader.CopyTo(image, offset);
        copy.CopyTo(image, offset + 550);
        mode.CopyTo(image, offset + 1024);
        setup.CopyTo(image, offset + 1056);
        image.AsSpan(offset + 1184, 64).Fill(255);
        new byte[] { 1, 0, 0 }.CopyTo(image, offset + 1184);
        new byte[] { 18, 18, 18 }.CopyTo(image, offset + 1200);
        new byte[] { 8, 0, 0 }.CopyTo(image, offset + 1216);
        new byte[] { 16, 0, 0 }.CopyTo(image, offset + 1232);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games[0].VerticalMirroring, Is.False);
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE502));
        Assert.That(games[1].Trainer.Span[1], Is.EqualTo(2));
        Assert.That(games[2].Trainer.Span[1], Is.Zero);
        Assert.That(games[2].Trainer.Span.Slice(5, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, 0xC0 }));
    }

    [Test]
    public void fk23c_should_find_parallel_columns_and_an_entry_patched_after_the_bank_copy()
    {
        // Arrange
        var image = Image(176, 32, 64);
        var table = 0x6BA00;
        for (var index = 1; index <= 4; index++)
        {
            Word(image, index * 131072 - 4, 0xE500 + index);
        }
        byte[] loader = [0xA9, 0x12, 0x8D, 0x10, 0x50, 0xA9, 0, 0x8D, 0x11, 0x50,
            0xA9, 0, 0x8D, 0x12, 0x50, 0x6C, 0xFC, 0xFF];
        byte[] patch = [0xA5, 0x24, 0xC9, 2, 0xD0, 15, 0xA9, 0x4C, 0x8D, 0x0F, 3, 0xA9, 0xAB,
            0x8D, 0x10, 3, 0xA9, 0xFE, 0x8D, 0x11, 3, 0x60];
        byte[] copy = [0xA5, 0x24, 0xA8, 0xB9, 18, 3, 0x8D, 1, 3, 0xB9, 34, 3, 0x8D, 6, 3,
            0xB9, 50, 3, 0x8D, 11, 3];
        loader.CopyTo(image, 16 + table);
        image.AsSpan(16 + table + 18, 48).Fill(255);
        new byte[] { 18, 18, 18, 18 }.CopyTo(image, 16 + table + 18);
        new byte[] { 0, 16, 24, 8 }.CopyTo(image, 16 + table + 34);
        new byte[] { 0, 32, 48, 16 }.CopyTo(image, 16 + table + 50);
        patch.CopyTo(image, 16 + table + 0xD0);
        copy.CopyTo(image, 16 + table + 0x219);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE501, 0xE503, 0xFEAB, 0xE502 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32, 48, 16 }));
    }

    [Test]
    public void fk23c_should_keep_rows_after_a_special_choice_in_the_middle_of_a_table()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        Word(image, 131072 - 4, 0xC001);
        Word(image, 262144 - 4, 0xD002);
        Word(image, 393216 - 4, 0xEA04);
        byte[] lookup = [0xAD, 0x30, 0, 0x0A, 0x0A, 0xA8, 0xB9, 0x80, 0xF7, 0x8D, 0x10, 6,
            0xB9, 0x81, 0xF7, 0x8D, 0x11, 6, 0xB9, 0x82, 0xF7, 0x8D, 0x12, 6];
        byte[] switcher = [0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xAD, 0x10, 6, 0x8D, 0x10, 0x50,
            0xAD, 0x11, 6, 0x8D, 0x11, 0x50, 0xAD, 0x12, 6, 0x8D, 0x12, 0x50,
            0xAD, 0x30, 0, 0xC9, 1, 0xD0, 3, 0x4C, 1, 0xE0, 0x6C, 0xFC, 0xFF, 0x60];
        lookup.CopyTo(image, 16 + 0x7F690);
        switcher.CopyTo(image, 16 + 0x7F740);
        new byte[] { 18, 0, 48, 0, 18, 24, 0, 0, 18, 16, 32, 0, 18, 8, 16, 0 }.CopyTo(image, 16 + 0x7F780);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC001, 0xE001, 0xEA04, 0xD002 }));
    }

    [Test]
    public void fk23c_should_exclude_unused_records_pointing_past_the_installed_program_memory()
    {
        // Arrange
        var image = Image(176, 8, 8, 1);
        byte[] lookup = [0x0A, 0xA8, 0xB9, 0, 0xF6, 0x85, 3, 0xB9, 1, 0xF6, 0x85, 4,
            0xA0, 0, 0xB1, 3, 0x99, 0x60, 5, 0xC8, 0xC0, 10, 0xD0, 0xF6,
            0xAD, 0x60, 5, 0x85, 3, 0xAD, 0x61, 5, 0x85, 4];
        byte[] switcher = [.. Switch(0x62), 0x6C, 3, 0, 0x60];
        byte[] records = [6, 0xF6, 12, 0xF6, 18, 0xF6, 0x31, 0x80, 0x64, 0, 4, 0,
            0x16, 0xC0, 0x73, 5, 7, 1, 0x11, 0xC0, 0x73, 13, 11, 0];
        lookup.CopyTo(image, 16 + 0x1F900);
        switcher.CopyTo(image, 16 + 0x1F940);
        records.CopyTo(image, 16 + 0x1F600);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8031, 0xC016 }));
    }

    [Test]
    public void fk23c_should_take_the_direct_last_game_from_an_indexed_register_row()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        Word(image, 131072 - 4, 0xC001);
        Word(image, 262144 - 4, 0xD002);
        byte[] lookup = [0xAD, 0xA0, 0, 0x0A, 0x0A, 0xA8, 0xB9, 0x80, 0xF7, 0x8D, 0x8D, 5,
            0xB9, 0x81, 0xF7, 0x8D, 0x8E, 5, 0xB9, 0x82, 0xF7, 0x8D, 0x8F, 5];
        byte[] switcher = [0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xAD, 0x8D, 5, 0x8D, 0x10, 0x50,
            0xAD, 0x8E, 5, 0x8D, 0x11, 0x50, 0xAD, 0x8F, 5, 0x8D, 0x12, 0x50,
            0xAD, 0xA0, 0, 0xC9, 2, 0xD0, 3, 0x4C, 0x55, 0xFE, 0x6C, 0xFC, 0xFF, 0x60];
        lookup.CopyTo(image, 16 + 0x776F0);
        switcher.CopyTo(image, 16 + 0x77740);
        new byte[] { 18, 8, 16, 0, 18, 0, 0, 0, 18, 16, 32, 0 }.CopyTo(image, 16 + 0x77780);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xD002, 0xC001, 0xFE55 }));
        Assert.That(games[2].CharacterRom.Length, Is.EqualTo(131072));
    }

    [Test]
    public void fk23c_should_read_a_six_byte_record_once_per_distinct_pointer()
    {
        // Arrange
        var image = Image(176, 16, 16, 1);
        byte[] lookup = [0x0A, 0xA8, 0xB9, 0, 0xF6, 0x85, 0x53, 0xB9, 1, 0xF6, 0x85, 0x54,
            0xA0, 0, 0xB1, 0x53, 0x99, 0x60, 5, 0xC8, 0xC0, 10, 0xD0, 0xF6,
            0xAD, 0x60, 5, 0x85, 0x53, 0xAD, 0x61, 5, 0x85, 0x54];
        byte[] switcher = [.. Switch(0x62), 0x6C, 0x53, 0, 0x60];
        byte[] records = [6, 0xF6, 12, 0xF6, 12, 0xF6, 0x31, 0x80, 0x64, 0, 4, 0, 0x16, 0xC0, 0x73, 5, 7, 1];
        lookup.CopyTo(image, 16 + 0x3F900);
        switcher.CopyTo(image, 16 + 0x3F940);
        records.CopyTo(image, 16 + 0x3F600);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8031, 0xC016 }));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(16384));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(10));
        Assert.That(games[1].VerticalMirroring, Is.False);
    }

    [Test]
    public void fk23c_should_keep_cnrom_page_selection_for_small_games_with_multiple_pattern_banks()
    {
        // Arrange
        var image = Image(176, 16, 16, 1);
        byte[] lookup = [0x0A, 0xA8, 0xB9, 0, 0xF6, 0x85, 3, 0xB9, 1, 0xF6, 0x85, 4,
            0xA0, 0, 0xB1, 3, 0x99, 0x60, 5, 0xC8, 0xC0, 10, 0xD0, 0xF6,
            0xAD, 0x60, 5, 0x85, 3, 0xAD, 0x61, 5, 0x85, 4];
        byte[] switcher = [.. Switch(0x62), 0x6C, 3, 0, 0x60];
        byte[] records = [4, 0xF6, 10, 0xF6, 0x27, 0x80, 0x44, 2, 4, 0, 0x30, 0xC0, 0x73, 5, 9, 1];
        lookup.CopyTo(image, 16 + 0x3F900);
        switcher.CopyTo(image, 16 + 0x3F940);
        records.CopyTo(image, 16 + 0x3F600);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].MapperNumber, Is.EqualTo(3));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(32));
        Assert.That(games[1].MapperNumber, Is.EqualTo(0));
        Assert.That(games[1].CharacterRom.Length, Is.EqualTo(8192));
    }

    [Test]
    public void fk23c_should_resolve_an_executable_record_with_either_vector_or_direct_jump()
    {
        // Arrange
        var image = Image(176, 32, 64, 1);
        Word(image, 131072 - 4, 0xFF52);
        byte[] lookup = [0x0A, 0xA8, 0xB9, 0, 0xB5, 0x85, 3, 0xB9, 1, 0xB5, 0x85, 4,
            0xA0, 0, 0xB1, 3, 0x99, 0x60, 5, 0xC8, 0xC0, 10, 0xD0, 0xF6];
        byte[] switcher = [.. Switch(0x63), 0x4C, 0x60, 5, 0x60];
        byte[] records = [4, 0xB5, 11, 0xB5, 0x6C, 0xFC, 0xFF, 18, 0, 0, 0, 0x4C, 0xA5, 0xE0, 18, 8, 16, 0];
        lookup.CopyTo(image, 16 + 0x7B900);
        switcher.CopyTo(image, 16 + 0x7B940);
        records.CopyTo(image, 16 + 0x7B500);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF52, 0xE0A5 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 16 }));
    }

    private byte[] Switch(byte address) => [0xA9, 0x44, 0x8D, 0xF3, 0x5F,
        0xAD, address, 5, 0x8D, 0xF0, 0x5F, 0xAD, (byte)(address + 1), 5, 0x8D, 0xF1, 0x5F,
        0xAD, (byte)(address + 2), 5, 0x8D, 0xF2, 0x5F, 0xAD, (byte)(address + 3), 5, 0x8D, 0, 0xA0];

    private void Word(byte[] image, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + offset), (ushort)value);

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
}
