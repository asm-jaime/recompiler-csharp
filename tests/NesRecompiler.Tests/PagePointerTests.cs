using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class PagePointerTests : BoardFixture
{
    [Test]
    public void mapper200_should_read_the_active_pages_and_run_the_parameter_stores()
    {
        // Arrange
        var image = Image(200, 8, 8);
        byte[] pages = [0xA4, 0x32, 0xB9, 0x19, 0xCC, 0x85, 3, 0xB9, 0x1F, 0xCC, 0x85, 2, 0x20, 0xF0, 0xD9,
            0x65, 2, 0x85, 0, 0xA9, 0, 0x65, 3, 0x85, 1, 0x60, 0xCC];
        pages.CopyTo(image, 16 + 0xC00);
        image[16 + 0xC20] = 0x28;
        new byte[] { 0, 0, 0, 12, 12, 0xC0, 6, 1, 5, 0xDA, 0xD0, 11, 11, 0xC0, 0x10, 2 }
            .CopyTo(image, 16 + 0xC28);
        new byte[] { 0x8D, 0x80, 1, 0x60 }.CopyTo(image, 16 + 0x1AD0);
        new byte[] { 0xAD, 0xF1, 7, 0x29, 15, 0xA8, 0xB9, 0x43, 0xD4, 0x85, 0, 0xB9, 0x46, 0xD4, 0x85, 1,
            0x4C, 0x49, 0xD4, 1, 1, 1, 1, 1, 2 }.CopyTo(image, 16 + 0x1430);
        byte[] launch = [0xA9, 0x8D, 0x9D, 0, 4, 0xA9, 0x9F, 0x9D, 2, 4, 0xEA, 0xB1, 0, 0x9D, 1, 4, 0xC8,
            0xE8, 0xE8, 0xE8, 0xEA, 0xEA, 0xA9, 0x4C, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4];
        launch.CopyTo(image, 16 + 0x1A6D);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC006, 0x7000 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 32, 24 }));
        Assert.That(games[1].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 5, 0x8D, 0x80, 1, 0x4C, 0x10, 0xC0 }));
    }
}
