using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OuterMemoryTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void mapper_45_should_follow_the_size_columns_before_the_startup_selection()
    {
        // Arrange
        var image = Image(45, 8, 5);
        for (var index = 1; index <= 4; index++)
        {
            new byte[] { (byte)index, 0xC0 }.CopyTo(image, 16 + index * 16384 - 4);
        }
        var page = 16 + 7 * 16384;
        byte[] setup = [0x85, 32, 0x20, 0, 0xE3, 0x20, 0x20, 0xE3, 0x20, 0x80, 0xE3, 0x20, 0xA0, 0xE3,
            0xA6, 32, 0xBD, 0x0A, 0xE4, 0x85, 38, 0x60];
        byte[] programs = [0xA9, 0, 0x85, 35, 0xA5, 32, 0xF0, 15, 0xA2, 0, 0xA5, 35, 0x18, 0x7D, 0, 0xE4,
            0x85, 35, 0xE8, 0xE4, 32, 0x90, 0xF3, 0x60];
        byte[] characters = [0xA9, 0, 0x85, 33, 0x85, 34, 0xA5, 32, 0xF0, 30, 0xA2, 0, 0xA5, 33, 0x18,
            0x7D, 5, 0xE4, 0x85, 33, 0x65, 34, 0x85, 34, 0xE8, 0xE4, 32, 0x90, 0xEF];
        byte[] choose = [0xAE, 0xC4, 2, 0xE0, 4, 0x90, 1, 0xE8, 0xBD, 15, 0xE4,
            0x20, 0, 0xE2, 0xA5, 32, 0x4C, 0, 4, 0xA2, 0, 0xA5, 33, 0x8D, 0, 0x60,
            0xA5, 35, 0x0A, 0x8D, 0, 0x60, 0xA5, 34, 0x0A, 0x0A, 0x0A, 0x0A, 5, 37, 0x8D, 0, 0x60,
            0xA5, 36, 9, 0xC0, 0x8D, 0, 0x60];
        setup.CopyTo(image, page + 0x2200);
        programs.CopyTo(image, page + 0x2300);
        characters.CopyTo(image, page + 0x2320);
        choose.CopyTo(image, page + 0x2160);
        new byte[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 0, 1, 0, 2, 0, 3, 1, 4 }
            .CopyTo(image, page + 0x2400);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC003, 0xC001, 0xC004, 0xC002 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false, false }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 16, 0, 24, 8 }));
    }

    private void CopyFromCharacterRom(byte[] image)
    {
        byte[] copy = [0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 0, 0xC8, 0xD0, 0xF8, 0xE6,
            1, 0xA5, 1, 0xC9, 8, 0xD0, 0xF0, 0x4C, 0, 3];
        copy.CopyTo(image, 16 + 0x7FE80);
        for (var index = 1; index <= 4; index++)
        {
            new byte[] { (byte)index, 0xF0 }.CopyTo(image, 16 + index * 131072 - 4);
        }
    }

    [Test]
    public void fk23c_should_follow_the_branch_back_to_the_indirect_byte_read()
    {
        // Arrange
        var image = Image(176, 32, 64);
        CopyFromCharacterRom(image);
        var page = 16 + 524288 + 0x1B200;
        byte[] selector = [0x78, 0xD8, 0xA5, 0x71, 0x0A, 0xAA, 0xBD, 0x50, 4, 0x85, 2,
            0xBD, 0x51, 4, 0x85, 3, 0xA0, 0, 0xB1, 2, 0x99, 0, 3, 0xC8, 0xC0, 0x40, 0x90, 0xF6];
        selector.CopyTo(image, page);
        byte[] action = [0xA9, 0, 0x8D, 0, 0xA0, 0xA9, 0x12, 0x8D, 0xF0, 0x5F, 0xA9, 0, 0x8D, 0xF1,
            0x5F, 0xA9, 0, 0x8D, 0xF2, 0x5F, 0x6C, 0xFC, 0xFF];
        action.CopyTo(image, page + 0x100);
        action[11] = 24;
        action.CopyTo(image, page + 0x117);
        new byte[] { 23, 4, 0, 4 }.CopyTo(image, page + 0x150);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 48, 0 }));
    }

    [Test]
    public void fk23c_should_resolve_handlers_copied_from_character_rom_in_pointer_order()
    {
        // Arrange
        var image = Image(176, 32, 64);
        CopyFromCharacterRom(image);
        var page = 16 + 524288 + 0x1B200;
        byte[] selector = [0x78, 0xD8, 0xA5, 0x71, 0x0A, 0xAA, 0xBD, 0x50, 4, 0x85, 2,
            0xBD, 0x51, 4, 0x85, 3, 0xA0, 0, 0xB1, 2, 0x99, 0, 3, 0xC8, 0xC0, 0x40, 0x90, 0xF5];
        selector.CopyTo(image, page);
        byte[] actions = [0xA9, 0, 0x8D, 0, 0xA0, 0xA9, 0x12, 0x8D, 0xF0, 0x5F, 0xA9, 0, 0x8D, 0xF1,
            0x5F, 0xA9, 0, 0x8D, 0xF2, 0x5F, 0x6C, 0xFC, 0xFF, 0xA9, 0, 0x8D, 0, 0xA0, 0xA9, 0x12,
            0x8D, 0xF0, 0x5F, 0xA9, 24, 0x8D, 0xF1, 0x5F, 0xA9, 48, 0x8D, 0xF2, 0x5F, 0x4C, 0x40, 0xFF];
        actions.CopyTo(image, page + 0x100);
        new byte[] { 23, 4, 0, 4 }.CopyTo(image, page + 0x150);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF40, 0xF001 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 48, 0 }));
    }

    [Test]
    public void mapper_45_should_find_the_routines_reached_through_a_ram_directory_in_character_data()
    {
        // Arrange
        var image = Image(45, 32, 64);
        CopyFromCharacterRom(image);
        var page = 16 + 524288 + 0x25800;
        byte[] selector = [0x78, 0xD8, 0xA5, 0x71, 0x0A, 0xA8, 0xAD, 0x71, 4, 0x85, 2, 0xAD, 0x72,
            4, 0x85, 3, 0xB1, 2, 0x85, 4, 0xC8, 0xB1, 2, 0x85, 5, 0x6C, 4, 0];
        selector.CopyTo(image, page);
        byte[] actions = [0xA9, 0, 0x8D, 0, 0x60, 0xA9, 0, 0x8D, 0, 0x60, 0xA9, 0x0E, 0x8D, 0, 0x60,
            0xA9, 0xF0, 0x8D, 0, 0x60, 0x4C, 0, 0xC0, 0xA9, 0x80, 0x8D, 0, 0x60, 0xA9, 16, 0x8D,
            0, 0x60, 0xA9, 0x0E, 0x8D, 0, 0x60, 0xA9, 0xF0, 0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF];
        actions.CopyTo(image, page + 0x100);
        new byte[] { 0x73, 4, 0, 4, 23, 4, 46, 4 }.CopyTo(image, page + 0x171);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC000, 0xF002 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 128 }));
    }

    [Test]
    public void mapper_45_should_read_eight_byte_choices_in_character_rom_with_direct_or_indirect_entries()
    {
        // Arrange
        var image = Image(45, 32, 64);
        CopyFromCharacterRom(image);
        var page = 16 + 524288 + 0x51800;
        byte[] selector = [0x78, 0xD8, 0xA5, 14, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0x40, 4,
            0x99, 22, 0, 0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, 0xA2, 0, 0xB5, 22, 0x8D, 0, 0xA0, 0xA0,
            100, 0xA2, 1, 0xB5, 22, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6];
        selector.CopyTo(image, page);
        byte[] table = [0, 0, 0, 15, 0xF0, 0xFF, 0xFC, 1, 0, 0x80, 16, 14, 0xF0, 0xF4, 0, 0];
        table.CopyTo(image, page + 0x140);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF001, 0xF400 }));
    }
}
