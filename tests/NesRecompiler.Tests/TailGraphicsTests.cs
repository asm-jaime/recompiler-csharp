using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class TailGraphicsTests : BoardFixture
{
    private byte[] Menu(int mapper, byte graphics, byte first, byte second)
    {
        var image = Image(mapper, 32, 0);
        var menu = 16 + 30 * 16384;
        byte[] load = [0xA6, 6, 0xBD, 0x20, 0x82, 0x85, 10, 0xA9, 0x8D, 0x8D, 0, 4, 0xA9, 0x80, 0x8D, 2, 4,
            0xBD, 0x22, 0x82, 0x8D, 1, 4, 0xBD, 0x30, 0x82, 0x85, 1, 0xBD, 0x32, 0x82, 0x85, 0,
            0xA0, 15, 0xB1, 0, 0x99, 0, 7, 0x88, 0x10, 0xF8, 0xC8, 0xB9, 0, 0x83, 0x99, 3, 4, 0xC8, 0xD0, 0xF7,
            0xBD, 0x40, 0x82, 0x85, 0, 0xBD, 0x42, 0x82, 0x85, 1, 0xB1, 0, 0x99, 0, 5, 0xC8, 0xD0, 0xF8,
            0x20, 0x4A, 0x87, 0x4C, 0, 4];
        load.CopyTo(image, menu + 0x400);
        new byte[] { 0xC0, 0xE0, graphics, graphics }.CopyTo(image, menu + 0x220);
        new byte[] { 0x81, 0xC1, 0, 0 }.CopyTo(image, menu + 0x230);
        new byte[] { 0x50, 0x5A, 0x82, 0x82 }.CopyTo(image, menu + 0x240);
        new byte[] { 0x8D, first, 0x80, 0xA9, 0x10, 0x4C, 4, 0x80, 0, 0, 0x8D, second, 0x80, 0x4C, 0x18, 0xC0 }
            .CopyTo(image, menu + 0x250);
        image[menu + 0x100] = 17;
        image[menu + 0x4100] = 19;
        return image;
    }

    [Test]
    public void mapper61_should_copy_the_selected_graphics_and_replace_the_last_tile_from_the_menu()
    {
        // Arrange
        var image = Menu(61, 0x3A, 0, 0xB1);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 42, 43 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[^16]), Is.EqualTo(new[] { 17, 19 }));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x10, 0x4C, 4, 0x80 }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC018));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(6));
    }

    [Test]
    public void mapper231_should_use_its_board_for_both_program_and_graphics_registers()
    {
        // Arrange
        var image = Menu(231, 0x2A, 0x7C, 0x43);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 22, 23 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 56, 4 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384 }));
    }
}
