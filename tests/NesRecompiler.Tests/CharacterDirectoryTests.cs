using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CharacterDirectoryTests : BoardFixture
{
    [Test]
    public void mapper229_should_use_the_directory_copied_from_character_rom_and_stop_at_the_cursor_wrap()
    {
        // Arrange
        var image = Image(229, 8, 8);
        var menu = 16 + 8 * 16384 + 0x1200;
        new byte[] { 0xA9, 0, 0x8D, 0x20, 0xC0, 0xA9, 0x12, 0x20, 0x98, 0, 0x8D, 0x6A, 0x80, 0x4C, 0, 4 }
            .CopyTo(image, 16 + 0x3120);
        new byte[] { 0xA9, 1, 0x85, 0x34, 0x4C, 0, 4 }.CopyTo(image, menu + 0x40);
        byte[] select = [0xA5, 0x34, 0x8D, 1, 1, 0x0A, 0x65, 0x34, 0xAA, 0xBD, 0x70, 6, 0x85, 0x10,
            0xE8, 0xBD, 0x70, 6, 0x85, 0x11, 0xE8, 0xBD, 0x70, 6, 0xAA, 0x9D, 0, 0x80];
        select.CopyTo(image, menu + 0x80);
        new byte[] { 0x20, 0x81, 1, 0x42, 0xC1, 0x26, 0x60, 0xC0, 4 }.CopyTo(image, menu + 0x270);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8120, 0xC142 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384 }));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(12));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 48 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void mapper229_should_leave_single_programs_without_a_character_directory_alone()
    {
        // Arrange
        var image = Image(229, 8, 8);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }
}
