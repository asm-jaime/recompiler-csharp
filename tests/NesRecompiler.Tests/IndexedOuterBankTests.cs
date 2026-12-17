using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndexedOuterBankTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_45_should_follow_paged_records_and_keep_the_selected_ram_byte()
    {
        // Arrange
        var image = Image(45, 8, 16);
        var menu = 16 + 7 * 16384;
        byte[] read = [0xA2, 0, 0xA4, 0x18, 0xB1, 0, 0xC9, 0x20, 0xB0, 0x11, 0x0A, 0x0A, 0x0A,
            0xA8, 0xB9, 0, 0xE8, 0x9D, 0xF0, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x60];
        read.CopyTo(image, menu + 0x2B10);
        byte[] transfer = [0xAD, 0xF3, 4, 0x8D, 0, 0x60, 0xAD, 0xF4, 4, 0x8D, 0, 0x60,
            0xAD, 0xF5, 4, 0x8D, 0, 0x60, 0xAD, 0xF6, 4, 0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF];
        transfer.CopyTo(image, menu + 0x3A30);
        byte[] table = [0x45, 5, 1, 8, 0, 10, 0xFE, 0, 0x25, 6, 0, 16, 2, 10, 0xFE, 1,
            0x33, 0x14, 0, 24, 4, 10, 0xFE, 2];
        table.CopyTo(image, menu + 0x2800);
        new byte[] { 0x42, 0xC0 }.CopyTo(image, 16 + 16384 - 4);
        new byte[] { 0x18, 0xE0 }.CopyTo(image, 16 + 32768 - 4);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new byte[] { 0, 2 }));
        Assert.That(games[0].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0, 0x8D, 0x45, 5, 0x4C, 0x42, 0xC0 }));
        Assert.That(games[1].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 1, 0x8D, 0x25, 6, 0x4C, 0x18, 0xE0 }));
        Assert.That(games[0].VerticalMirroring, Is.False);
    }

    [Test]
    public void mapper_45_should_get_character_ram_contents_from_the_selected_program_page()
    {
        // Arrange
        var image = Image(45, 8, 0);
        var menu = 16 + 7 * 16384;
        byte[] read = [0xA2, 0, 0xA4, 0x18, 0xB1, 0, 0xC9, 0x20, 0xB0, 0x11, 0x0A, 0x0A, 0x0A,
            0xA8, 0xB9, 0, 0xCB, 0x9D, 0x30, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x60];
        read.CopyTo(image, menu + 0x0EE0);
        byte[] copy = [0xA2, 4, 0xBD, 0x33, 4, 0x9D, 0x48, 4, 0xCA, 0x10, 0xF7];
        copy.CopyTo(image, menu + 0x085D);
        byte[] transfer = [0xBD, 0x48, 4, 0x8D, 0, 0x60, 0xE8, 0xE0, 4, 0xD0, 0xF5];
        transfer.CopyTo(image, menu + 0x3F37);
        byte[] table = [0x85, 0, 0x80, 0, 0, 10, 0xFE, 0, 2, 0, 0x80, 0, 2, 10, 0xFE, 1];
        table.CopyTo(image, menu + 0x0B00);
        new byte[] { 0x42, 0xC0 }.CopyTo(image, 16 + 16384 - 4);
        new byte[] { 0x18, 0xE0 }.CopyTo(image, 16 + 32768 - 4);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new byte[] { 5, 2 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void mapper_45_should_order_variable_length_descriptors_by_the_label_index()
    {
        // Arrange
        var image = Image(45, 8, 16);
        var menu = 16 + 7 * 16384;
        byte[] lookup = [0xA9, 0x10, 0x18, 0x6D, 0x6D, 5, 0x85, 0x93, 0xA9, 0xE4, 0x6D, 0x6E, 5, 0x85, 0x94,
            0xA0, 2, 0xB1, 0x93, 0x0A, 0xA8, 0xB9, 0, 0xE8, 0x85, 0x93, 0xB9, 1, 0xE8, 0x85, 0x94,
            0xA0, 0, 0xB1, 0x93, 0x99, 0x60, 5, 0xC8, 0xC0, 10, 0xD0, 0xF6];
        lookup.CopyTo(image, menu + 0x2E6A);
        byte[] transfer = [0xAD, 0x60, 5, 0x8D, 0, 0x60, 0xAD, 0x61, 5, 0x8D, 0, 0x60, 0xAD, 0x62, 5,
            0x8D, 0, 0x60, 0xAD, 0x63, 5, 0x8D, 0, 0x60, 0xAD, 0x64, 5, 0x8D, 0, 0xA0];
        transfer.CopyTo(image, menu + 0x2EBD);
        new byte[] { 0, 0xE6, 1, 0, 4, 0xE6, 0, 0 }.CopyTo(image, menu + 0x2410);
        byte[] table = [4, 0xE8, 11, 0xE8, 8, 0, 10, 0xFE, 1, 0, 1, 16, 2, 10, 0xFE, 0, 0, 1, 7];
        table.CopyTo(image, menu + 0x2800);
        new byte[] { 0x42, 0xC0 }.CopyTo(image, 16 + 16384 - 4);
        new byte[] { 0x18, 0xE0 }.CopyTo(image, 16 + 32768 - 4);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new byte[] { 2, 0 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void mapper_45_should_read_the_longest_group_of_six_byte_rows_with_two_setup_values()
    {
        // Arrange
        var image = Image(45, 16, 32);
        var menu = 16 + 3 * 16384;
        byte[] read = [0xA5, 0x61, 0x0A, 0x85, 9, 0x0A, 0x18, 0x65, 9, 0x85, 9, 0xA5, 0x69, 0x0A, 0xA8,
            0xB9, 0x80, 0xF0, 0x18, 0x65, 9, 0x85, 0x16, 0xB9, 0x81, 0xF0, 0x69, 0, 0x85, 0x17, 0xA0, 0,
            0xB1, 0x16, 0x99, 0x62, 0, 0xC8, 0xC0, 6, 0x90, 0xF6];
        read.CopyTo(image, menu + 0x3041);
        byte[] write = [0xA5, 0x66, 0x8D, 0x10, 1, 0xA5, 0x67, 0x8D, 0x11, 1, 0xA0, 0, 0xB9, 0x62, 0,
            0x8D, 0, 0x60, 0xC8, 0xC0, 4, 0x90, 0xF5, 0x6C, 0xFC, 0xFF];
        write.CopyTo(image, menu + 0x3200);
        byte[] tables = [0x84, 0xF0, 0x90, 0xF0, 0, 0, 14, 0xF0, 0, 0, 0x80, 16, 14, 0xF0, 0, 0,
            0, 0, 14, 0xF0, 0, 0, 0x80, 16, 14, 0xF0, 0, 0, 0x80, 16, 14, 0xF0, 1, 2];
        tables.CopyTo(image, menu + 0x3080);
        new byte[] { 0x42, 0xC0 }.CopyTo(image, 16 + 131072 - 4);
        new byte[] { 0x18, 0xE0 }.CopyTo(image, 16 + 262144 - 4);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games[2].Trainer.Span[..10].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 1, 0x8D, 0x10, 1, 0xA9, 2, 0x8D, 0x11, 1 }));
    }
}
