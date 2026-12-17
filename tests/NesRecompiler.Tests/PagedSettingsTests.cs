using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class PagedSettingsTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private byte[] Menu(int mapper, int menuBank, int directoryBank)
    {
        var image = Image(mapper, 32, 0);
        var menu = 16 + menuBank * 16384;
        byte[] launch = [0xA5, 0x32, 0x0A, 0x0A, 0xA8, 0xA2, 2, 0xB9, 0x7C, 0xCA, 0x95, 0xC4, 0xC8, 0xCA, 0xD0, 0xF7,
            0xA5, 0x33, 0x0A, 0x0A, 0x0A, 0xA8, 0xB1, 0xC5, 0x8D, 1, 4, 0xC8, 0xA9, 0, 0x85, 0xC9, 0x85, 0xCA,
            0xB1, 0xC5, 0x85, 0xC9, 0x18, 0xA2, 3, 6, 0xC9, 0x26, 0xCA, 0xCA, 0xD0, 0xF9,
            0x18, 0xA5, 0xC9, 0x69, 0xC8, 0x85, 0, 0xA5, 0xCA, 0x69, 0xD5, 0x85, 1];
        launch.CopyTo(image, menu + 0x930);
        new byte[] { 0xA9, 1, 0x85, 0xD2, 0xA9, 3, 0x85, 0xD3, 0x20, 0x20, 0xCB }.CopyTo(image, menu + 0xA50);
        new byte[] { 0x8D, 0, 0x84, 0xAD, 0x3F, 0xCA, 0x8D, (byte)(directoryBank * 4), 0x80, 0x60 }.CopyTo(image, menu + 0xA60);
        new byte[] { 0xB0, 0 }.CopyTo(image, menu + 0xA80);
        new byte[] { 1, 1, 0, 1, 0, 0, 0, 0, 2, 2, 0, 2, 0, 0, 0, 0, 1, 1, 0, 1 }
            .CopyTo(image, 16 + directoryBank * 16384 + 0x3000);
        new byte[] { 0x48, 0x29, 0x8D, 0x85, 3, 0x91, 2, 0x68, 0x29, 2, 0xD0, 4, 0xA9, 0x80,
            0xD0, 2, 0xA9, 0xA0 }.CopyTo(image, menu + 0x9AC);
        new byte[] { 7, 0xFF, 4, 0xF0, 0xBA, 0xC0, 0x18, 1, 0, 0, 0x45, 0xF0, 0xC6, 0xC0, 0x18, 2 }
            .CopyTo(image, menu + 0x15D0);
        return image;
    }

    [Test]
    public void waixing_should_follow_the_page_register_and_keep_only_distinct_settings()
    {
        // Arrange
        var image = Menu(242, 0, 1);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 28, 34 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 11 }));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 1, 0x8D, 0xFF, 7 }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC018));
    }

    [Test]
    public void mapper227_should_keep_the_switched_group_for_an_unrom_selection_without_graphics()
    {
        // Arrange
        var image = Menu(227, 0, 7);
        new byte[] { 0, 0xF2, 0x60, 0xC0, 1 }.CopyTo(image, 16 + 0x15DA);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[1].MapperNumber, Is.EqualTo(2));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(48));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC001));
    }

    [Test]
    public void mapper236_should_apply_separate_inner_and_outer_addresses_after_graphics_copy()
    {
        // Arrange
        var image = SeparatePage();
        var menu = 16 + 7 * 16384;
        new byte[] { 0x86, 0x35, 0x22 }.CopyTo(image, menu + 0x15D2);
        new byte[] { 0x82, 0x24, 1 }.CopyTo(image, menu + 0x15DA);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 42, 24 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 13, 5 }));
    }

    [Test]
    public void switched_group_should_translate_the_address_latch_to_a_conflict_free_data_write()
    {
        // Arrange
        var image = Menu(242, 0, 1);
        new byte[] { 0, 0xF2, 0x60, 0xC0, 1 }.CopyTo(image, 16 + 0x15DA);
        new byte[] { 0x98, 0x0A, 0x0A, 9, 0, 0xA8, 0x99, 0x60, 0xF2, 0x60 }.CopyTo(image, image.Length - 64);

        // Act
        var game = Games(image)[1];

        // Assert
        Assert.That(game.Submapper, Is.EqualTo(1));
        Assert.That(game.ProgramRom.Span.Slice(game.ProgramRom.Length - 64, 4).ToArray(),
            Is.EqualTo(new byte[] { 0x8C, 0, 0x80, 0x60 }));
        Assert.That(image[^64], Is.EqualTo(0x98));
    }

    private byte[] SeparatePage()
    {
        var image = Menu(236, 7, 7);
        var menu = 16 + 7 * 16384;
        new byte[] { 0x20, 0x96, 0xCA, 0xA0, 0, 0xA2, 2, 0xB1, 0x96, 0xEA }.CopyTo(image, menu + 0x930);
        new byte[] { 0xA5, 0xBA, 0x85, 0x97, 0xA5, 0x32, 0x0A, 0x26, 0x97, 0x18, 0xEA, 0x69, 0xFE,
            0x85, 0x96, 0xEA, 0xEA, 0xA5, 0x97, 0xEA, 0xEA, 9, 0xFC, 0x85, 0x97, 0x60 }.CopyTo(image, menu + 0xA96);
        new byte[] { 0xF0, 0 }.CopyTo(image, menu + 0x3D00);
        return image;
    }

    [Test]
    public void mapper236_should_honor_an_unconditional_copy_from_graphics_page_zero()
    {
        // Arrange
        var image = SeparatePage();
        var menu = 16 + 7 * 16384;
        new byte[] { 0x48, 0xA0, 2, 0xB1, 0, 0xF0, 0, 0xA2, 0, 0x20, 0x93, 0xC9 }.CopyTo(image, menu + 0xA10);
        new byte[] { 0, 0x36, 0x22 }.CopyTo(image, menu + 0x15D2);
        new byte[] { 0, 0, 3 }.CopyTo(image, menu + 0x15DA);
        new byte[] { 0x99, 0, 0xF0, 0x60 }.CopyTo(image, image.Length - 64);
        image[16] = 91;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(91));
        Assert.That(games[1].CharacterRom.Length, Is.Zero);
        Assert.That(games[1].ProgramRom.Span[^64], Is.EqualTo(0x8C));
    }
}
