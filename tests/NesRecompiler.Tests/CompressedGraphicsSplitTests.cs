using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CompressedGraphicsSplitTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(226, 8, 0);
        byte[] launcher = [0x48, 0xA9, 0, 0x8D, 0, 0x80, 0x68, 0x48, 0x0A, 0xA8,
            0xB9, 0, 0x96, 0x85, 0, 0xB9, 1, 0x96, 0x85, 1, 0x68, 0x48, 0xA8, 0xB9, 8, 0x96, 0x85, 0x30,
            0x8D, 0, 0x80, 0x20, 0x20, 2, 0xA9, 0, 0x8D, 0, 0x80, 0x68, 0xA8, 0xB9, 16, 0x96,
            0xAA, 0xA0, 0, 0x84, 1, 0xA9, 2, 0x85, 0, 0xA9, 0xFF, 0x91, 0, 0x20, 0, 2, 0xA9, 2, 0xC5, 1,
            0xD0, 0xF3, 0xA9, 0xFF, 0x85, 0, 0x85, 1, 0x8E, 0, 0x80, 0, 0];
        launcher.CopyTo(image, 16 + 0x1400);
        new byte[] { 0x20, 0x80, 0x40, 0xC0 }.CopyTo(image, 16 + 0x1600);
        new byte[] { 6, 6 }.CopyTo(image, 16 + 0x1608);
        new byte[] { 0x62, 4, 0xFF }.CopyTo(image, 16 + 0x1610);
        new byte[] { 0x60, 0xCC }.CopyTo(image, 16 + 32768 - 4);
        new byte[] { 0xCC, 0xF0, 0x49, 0xE0 }.CopyTo(image, 16 + 3 * 16384 - 4);
        new byte[] { 0xF0, 0xD1, 0xF1, 0x83 }.CopyTo(image, 16 + 6 * 16384 - 4);
        new byte[] { 0, 0, 4, 0xB1, 0x83, 9, 7, 5, 0x7F, 0xF5, 0x1F, 2, 0x83, 0xFF }
            .CopyTo(image, 16 + 6 * 16384 + 0x20);
        new byte[] { 0xA0, 0x0C, 0x82, 7, 0xFF, 0xFF }.CopyTo(image, 16 + 7 * 16384 + 0x40);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_226_should_pair_the_independent_program_and_graphics_tables()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games.Select(game => game.MapperNumber), Is.All.Zero);
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE049, 0x83F1 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.All.EqualTo(8192));
        Assert.That(games[0].CharacterRom.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xB1, 0xB1, 0xB1, 0xB1, 9, 7, 5, 0 }));
        Assert.That(games[0].CharacterRom.Span[0x1FF6], Is.EqualTo(0x83));
        Assert.That(games[1].CharacterRom.Span[0xCA1], Is.EqualTo(0xFF));
    }

    [Test]
    public void mapper_226_should_continue_a_compressed_stream_in_the_previous_bank_pair()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xFC, 0xFF }.CopyTo(image, 16 + 0x1600);
        new byte[] { 0xFF, 1, 0x83, 0x90 }.CopyTo(image, image.Length - 4);
        new byte[] { 0xAB, 0xCD, 0xFF }.CopyTo(image, 16 + 4 * 16384);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].CharacterRom.Span.Slice(511, 3).ToArray(), Is.EqualTo(new byte[] { 0x90, 0xAB, 0xCD }));
    }

    [Test]
    public void mapper_226_should_collapse_only_identical_pairs()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0x20, 0x80 }.CopyTo(image, 16 + 0x1604);
        image[16 + 0x160A] = 6;
        new byte[] { 0x62, 0x62, 0xFF }.CopyTo(image, 16 + 0x1611);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(games[1].ResetVector));
        Assert.That(games[0].CharacterRom.ToArray(), Is.Not.EqualTo(games[1].CharacterRom.ToArray()));
    }

    [Test]
    public void mapper_226_should_reject_graphics_transfers_outside_pattern_memory()
    {
        // Arrange
        var image = Menu();
        image[16 + 6 * 16384 + 0x21] = 0x20;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_226_should_use_the_break_vector_instead_of_the_menu_reset_stub()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0x89, 0xE2 }.CopyTo(image, 16 + 3 * 16384 - 2);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE289));
    }

    [Test]
    public void mapper_226_should_honor_replaced_table_operands_in_the_ram_launcher()
    {
        // Arrange
        var image = Menu();
        byte[] patch = [0xA9, 0x97, 0x8D, 0x83, 2, 0x8D, 0x88, 2, 0x8D, 0x90, 2, 0x8D, 0xA2, 2,
            0xA9, 0x30, 0x8D, 0x82, 2, 0xA9, 0x31, 0x8D, 0x87, 2, 0xA9, 0x20, 0x8D, 0x8F, 2, 0xA9, 0x10, 0x8D, 0xA1, 2];
        patch.CopyTo(image, 16 + 0x1234);
        new byte[] { 4, 0x62, 0xFF }.CopyTo(image, 16 + 0x1710);
        new byte[] { 6, 6 }.CopyTo(image, 16 + 0x1720);
        new byte[] { 0x40, 0xC0, 0x20, 0x80 }.CopyTo(image, 16 + 0x1730);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x83F1, 0xE049 }));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(0xB1));
    }

    [Test]
    public void mapper_226_should_select_the_last_two_chips_after_a_half_size_first_chip()
    {
        // Arrange
        var console = Start(226, 96, 0);

        // Act
        console.Write(0x8001, 1);
        var first = console.Read(0x8000);
        console.Write(0x8000, 0x80);
        var second = console.Read(0x8000);

        // Assert
        Assert.That(first, Is.EqualTo(64));
        Assert.That(second, Is.EqualTo(128));
    }

    [Test]
    public void mapper_233_should_extract_both_halves_when_reset_selects_another_launcher()
    {
        // Arrange
        var image = Menu();
        Array.Resize(ref image, 16 + 64 * 16384);
        image[4] = 64;
        image[6] = 0x90;
        image.AsSpan(16, 8 * 16384).CopyTo(image.AsSpan(16 + 32 * 16384));
        image[16 + 35 * 16384 - 2] = 0xA5;
        image[16 + 38 * 16384 - 2] = 0x77;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE049, 0x83F1, 0xE0A5, 0x8377 }));
    }

    [Test]
    public void mapper_226_should_leave_single_games_without_three_table_lookups_alone()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x140A] = 0xA9;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }
}
