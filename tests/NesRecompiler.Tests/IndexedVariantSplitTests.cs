using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndexedVariantSplitTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(221, 16, 0);
        byte[] directory = [1, 3, 0, 0xAA, 0xAA, 0x50, 0xC0, 0x70, 0xC0, 0x50, 0xC0];
        directory.CopyTo(image, 16);
        new byte[] { 0x41, 0x24, 4, 8, 0xA9, 0x30, 0x8D, 1, 1, 0xEA }.CopyTo(image, 16 + 0x50);
        new byte[] { 0x42, 0x24, 0x0D, 0x13, 0xA9, 0x51, 0x85, 0x37, 0xEA }.CopyTo(image, 16 + 0x70);
        byte[] index = [0xB9, 0x40, 0, 0x85, 1, 0xA9, 3, 0x85, 8, 0xA9, 0xC0, 0x85, 9, 0xA5,
            0x0B, 0x0A, 0x18, 0x65, 9, 0x85, 9];
        index.CopyTo(image, 16 + 0x200);
        byte[] lookup = [0xB1, 8, 0x85, 14, 0xC8, 0xB1, 8, 0x85, 15, 0xA0, 0, 0xB1, 14, 0xC9, 0x24,
            0xF0, 13, 0xC9, 0x20, 0xD0, 2, 0xA9, 0, 0x8D, 7, 0x20, 0xC8, 0x4C, 0x13, 4,
            0xC8, 0xA6, 0x31, 0xB1, 14, 0x9D, 0xE0, 6, 0xC8, 0xB1, 14, 0x9D, 0xC0, 6];
        lookup.CopyTo(image, 16 + 0x300);
        byte[] select = [0xBD, 0x60, 6, 0x8D, 0xFB, 2, 0xBD, 0xA0, 6, 0x8D, 0xFC, 2,
            0xBD, 0xE0, 6, 0x8D, 0xFD, 2, 0xBD, 0xC0, 6, 0x8D, 0xFE, 2, 0xBD, 0x80, 6, 0x8D, 0xFF, 2,
            0xA9, 0xE0, 9, 0x0A, 0x8D, 0x1C, 2];
        select.CopyTo(image, 16 + 0x400);
        new byte[] { 0xC1, 0xD0 }.CopyTo(image, 16 + 16384 - 4);
        new byte[] { 0x13, 0xF0 }.CopyTo(image, 16 + 3 * 16384 - 4);
        new byte[] { 0xA1, 0x81 }.CopyTo(image, 16 + 6 * 16384 - 4);
        new byte[] { 0x39, 0xC0 }.CopyTo(image, 16 + 16 * 16384 - 4);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_221_should_extract_each_direct_choice_with_its_tiles_and_setup()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new byte[] { 4, 8 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new byte[] { 2, 7 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0xA9, 0x30, 0x8D, 1, 1 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x4C, 0xA1, 0x81 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_221_should_preserve_distinct_launch_parameters_for_one_program()
    {
        // Arrange
        var image = Menu();
        image[16 + 9] = 0x90;
        image.AsSpan(16 + 0x50, 10).CopyTo(image.AsSpan(16 + 0x90));
        image[16 + 0x95] = 0x60;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[0].ProgramRom.ToArray(), Is.EqualTo(games[2].ProgramRom.ToArray()));
        Assert.That(games[0].Trainer.ToArray(), Is.Not.EqualTo(games[2].Trainer.ToArray()));
    }

    [Test]
    public void mapper_221_should_preserve_picture_control_setup_before_game_entry()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xEA }.CopyTo(image, 16 + 0x54);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x8D, 0, 0x20, 0x8D, 1, 0x20 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_221_should_read_the_bank_pair_from_a_second_level_directory()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0x20, 0xC0, 0x30, 0xC0 }.CopyTo(image, 16 + 3);
        new byte[] { 1, 0x24, 0x0D, 0x13 }.CopyTo(image, 16 + 0x20);
        new byte[] { 2, 0x24, 4, 8 }.CopyTo(image, 16 + 0x30);
        new byte[] { 0xAA, 0xAA, 0x50, 0xC0, 0x70, 0xC0, 0x50, 0xC0 }.CopyTo(image, 16 + 0x10);
        image[16 + 0x206] = 0x10;
        new byte[] { 0, 0x41, 0x24, 0xA9, 7, 0x85, 3, 0xEA }.CopyTo(image, 16 + 0x50);
        new byte[] { 1, 0x42, 0x24, 0xEA }.CopyTo(image, 16 + 0x70);
        byte[] indexed = [0x0A, 0xAA, 0xBD, 3, 0xC0, 0x85, 4, 0xBD, 4, 0xC0, 0x85, 5];
        indexed.CopyTo(image, 16 + 0x30D);
        new byte[] { 0xB1, 4, 0x9D, 0xE0, 6, 0xC8, 0xB1, 4, 0x9D, 0xC0, 6 }.CopyTo(image, 16 + 0x328);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new byte[] { 8, 4 }));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0xA9, 7, 0x85, 3 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void mapper_221_should_retain_the_whole_inner_bank_group_and_start_in_the_fixed_window()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x52] = 0x22;
        image[16 + 0x53] = 0x22;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].MapperNumber, Is.EqualTo(221));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(8 * 16384));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(16));
        Assert.That(games[0].CharacterRom.Length, Is.Zero);
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x39, 0xC0 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_221_should_reject_a_pointer_outside_the_selected_menu_bank()
    {
        // Arrange
        var image = Menu();
        image[16 + 6] = 0x60;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_221_should_bypass_a_single_game_with_no_variant_directory()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x400] = 0;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }
}
