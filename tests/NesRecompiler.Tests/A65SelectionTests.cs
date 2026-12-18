using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class A65SelectionTests : BoardFixture
{
    [Test]
    public void mapper285_should_keep_all_32k_pages_sharing_the_game_switch_routine()
    {
        // Arrange
        var image = Image(285, 32, 0);
        new byte[] { 0xA5, 6, 0xC9, 1, 0xF0, 0xF3, 0xE6, 6 }.CopyTo(image, 16 + 0x200);
        byte[] select = [0xA6, 6, 0xBD, 8, 0x83, 0x85, 0x81, 0xBD, 10, 0x83, 0x85, 0x87, 0xBD, 12, 0x83, 0x85,
            0x86, 0x4C, 14, 0x83];
        select.CopyTo(image, 16 + 0x280);
        byte[] launch = [0xA9, 0x89, 0x8D, 0, 0xF0, 0x4C, 0, 0xC0, 7, 0xD0, 0xDD, 0x82, 0x21, 0x45,
            0xA6, 6, 0x4C, 0x80, 0];
        launch.CopyTo(image, 16 + 0x300);
        for (var bank = 8; bank < 16; bank++)
        {
            new byte[] { 0x09, 0xD0, 0x8D, 0x83, 0xFF, 0x68, 0x60 }.CopyTo(image, 16 + bank * 32768 + 0x7F94);
        }

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 262144 }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0x7000));
        var console = DendyConsole.PowerOn(games[1]);
        console.Write(0xFF83, 0xDC);
        Assert.That(console.Read(0x8000), Is.EqualTo(56));
    }

    [Test]
    public void mapper285_should_keep_the_selected_eight_banks_with_each_program_and_copy_its_switch_helper()
    {
        // Arrange
        var image = Image(285, 16, 0);
        var page = 16 + 3 * 16384;
        new byte[] { 0xA5, 5, 0xC9, 1, 0xF0, 0xF3, 0xE6, 5 }.CopyTo(image, page + 0x120);
        byte[] select = [0xA6, 5, 0xBD, 8, 0x82, 0x85, 0x81, 0xBD, 12, 0x82, 0x85, 0x87, 0xBD, 16, 0x82, 0x85, 0x86,
            0x4C, 20, 0x82];
        select.CopyTo(image, page + 0x180);
        byte[] launch = [0xA9, 0x89, 0x8D, 0, 0xF0, 0x4C, 0, 0xC0,
            7, 0x48, 0, 0, 0xDF, 0x81, 0, 0, 1, 8, 0, 0,
            0xA6, 5, 0xE0, 1, 0xF0, 3, 0x4C, 0x80, 0,
            0xA2, 0, 0xBD, 0x40, 0x82, 0x9D, 0x80, 1, 0xE8, 0xE0, 6, 0xD0, 0xF5, 0x4C, 0x80, 0];
        launch.CopyTo(image, page + 0x200);
        new byte[] { 0x09, 0x48, 0x8D, 0, 0xF0, 0x60 }.CopyTo(image, page + 0x240);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 285, 285 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 131072 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 16 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x7000 }));
        Assert.That(games[0].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 7, 0x8D, 0, 0xF0, 0x4C, 1, 0xDF }));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x09, 0x48, 0x8D, 0, 0xF0, 0x60 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 0x48, 0x8D, 0, 0xF0, 0x4C, 8, 0x81 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper285_should_preserve_page_one_selector_initialization_when_banks_are_not_in_order()
    {
        // Arrange
        var image = Image(285, 16, 0, 1);
        new byte[] { 0xA5, 6, 0xC9, 1, 0xF0, 0xF3, 0xE6, 6 }.CopyTo(image, 16 + 0x200);
        byte[] select = [0xA6, 6, 0xBD, 8, 0x83, 0x8D, 0x81, 1, 0xBD, 10, 0x83, 0x8D, 0x87, 1, 0xBD, 12, 0x83, 0x8D,
            0x86, 1, 0x4C, 14, 0x83];
        select.CopyTo(image, 16 + 0x280);
        byte[] launch = [0xA9, 0x89, 0x8D, 0, 0xF0, 0x4C, 0, 0xC0, 0x17, 0x0F, 0xDD, 0xC0, 0x21, 0x45,
            0xA6, 6, 0xE0, 1, 0xF0, 3, 0x4C, 0x80, 1,
            0xA9, 42, 0x85, 0x2B, 0x4C, 0x80, 1];
        launch.CopyTo(image, 16 + 0x300);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
        Assert.That(games[1].Trainer.Span[..12].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 42, 0x85, 0x2B, 0xA9, 15, 0x8D, 0, 0xF0, 0x4C, 0x45, 0xC0 }));
    }
}
