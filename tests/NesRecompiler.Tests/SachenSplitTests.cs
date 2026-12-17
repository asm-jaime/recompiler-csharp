using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SachenSplitTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(141, 8, 16);
        new byte[] { 0xE6, 0x44, 0xA5, 0x44, 0xC9, 2, 0x90, 4, 0xE9, 2, 0x85, 0x44 }.CopyTo(image, 16 + 0x110);
        new byte[] { 0xA6, 0x44, 0x8E, 0xFF, 2 }.CopyTo(image, 16 + 0x200 - 5);
        byte[] launch = [0xA9, 0, 0xAA, 0x95, 0, 0x9D, 0, 3, 0x9D, 0, 4, 0x9D, 0, 5, 0x9D, 0, 6, 0xE8, 0xD0, 0xEF,
            0xA2, 0, 0xBD, 0, 0x84, 0x9D, 0, 2, 0xE8, 0xE0, 0x60, 0x90, 0xF5, 0x4C, 0, 2];
        launch.CopyTo(image, 16 + 0x200);
        new byte[] { 1, 2, 1, 2, 2, 4 }.CopyTo(image, 16 + 0x300);
        byte[] setup = [0xA9, 0x18, 0x8D, 0xFE, 7, 0xA9, 0x19, 0x8D, 0xFF, 7, 0xAC, 0xFF, 2,
            0xA9, 4, 0x8D, 0, 0x41, 0xB9, 0, 0x83, 0x8D, 1, 0x41,
            0xA9, 7, 0x8D, 0, 0x41, 0xB9, 4, 0x83, 0x8D, 1, 0x41,
            0xA9, 5, 0x8D, 0, 0x41, 0xB9, 2, 0x83, 0x8D, 1, 0x41, 0x6C, 0xFC, 0xFF];
        setup.CopyTo(image, 16 + 0x400);
        new byte[] { 0x10, 0x80 }.CopyTo(image, 16 + 32768 - 4);
        new byte[] { 0x51, 0xA5, 0x21, 0x90 }.CopyTo(image, 16 + 2 * 32768 - 4);
        new byte[] { 0x91, 0xB7, 0x45, 0xCA }.CopyTo(image, 16 + 3 * 32768 - 4);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_141_should_select_aligned_groups_and_start_each_game_through_its_own_reset_vector()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 141, 141 }));
        Assert.That(games.Select(game => game.ResetVector), Is.All.EqualTo(0x7000));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 65536 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 8 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 32, 64 }));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x51, 0xA5 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x91, 0xB7 }), Is.GreaterThan(0));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0xB9, 2, 0x83 }), Is.EqualTo(-1));
    }

    [Test]
    public void mapper_141_should_honor_a_launcher_that_transfers_control_through_the_irq_vector()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x400 + 47] = 0xFE;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x21, 0x90 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x45, 0xCA }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_141_should_follow_register_tables_staged_in_work_ram_before_the_code_copy()
    {
        // Arrange
        var image = Menu();
        byte[] prefix = [0xA6, 0x44, 0xBD, 0, 0x83, 0x8D, 0x14, 7, 0xBD, 2, 0x83, 0x8D, 0x15, 7,
            0xBD, 4, 0x83, 0x8D, 0x16, 7];
        prefix.CopyTo(image, 16 + 0x200 - prefix.Length);
        byte[] setup = [0xA9, 0x18, 0x8D, 0xFE, 7, 0xA9, 0x19, 0x8D, 0xFF, 7,
            0xA2, 0, 0x8E, 0, 0x41, 0xBD, 0x10, 7, 0x8D, 1, 0x41, 0xE8, 0xE0, 6, 0x90, 0xF2,
            0xA9, 7, 0x8D, 0, 0x41, 0xAD, 0x16, 7, 0x8D, 1, 0x41, 0x6C, 0xFC, 0xFF];
        setup.CopyTo(image, 16 + 0x400);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 8 }));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xBD, 2, 0x83 }), Is.EqualTo(-1));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x8D, 0x15, 7 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_141_should_select_an_embedded_game_when_the_launch_flag_bypasses_the_menu()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x302] = 0;
        byte[] prefix = [0xA6, 0x44, 0x8E, 0xFF, 2, 0xE0, 0, 0xD0, 6, 0xA9, 1, 0x8D, 0x32, 7, 0x60];
        prefix.CopyTo(image, 16 + 0x200 - prefix.Length);
        new byte[] { 0xAD, 0x32, 7, 0xF0, 3, 0x4C, 0x40, 0xAD }.CopyTo(image, 16 + 0x180);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games[0].ProgramRom.Span[0], Is.Zero);
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x40, 0xAD }), Is.GreaterThan(0));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x10, 0x80 }), Is.EqualTo(-1));
    }

    [Test]
    public void mapper_141_should_follow_options_after_the_banked_rows_to_their_shared_game()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x115] = 4;
        byte[] prefix = [0xA6, 0x44, 0xE0, 2, 0x90, 11, 0x8A, 0x38, 0xE9, 2, 0x8D, 4, 7, 0xEE, 6, 7, 0x60,
            0x8E, 0xFF, 2];
        prefix.CopyTo(image, 16 + 0x200 - prefix.Length);
        new byte[] { 0xAD, 6, 7, 0xF0, 3, 0x4C, 0x40, 0xAD }.CopyTo(image, 16 + 0x180);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x40, 0xAD }), Is.GreaterThan(0));
        Assert.That(games[3].Trainer.ToArray(), Is.Not.EqualTo(games[2].Trainer.ToArray()));
    }

    [Test]
    public void mapper_141_should_ignore_unrelated_counters_between_the_cursor_and_launch()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xE6, 0x41, 0xA5, 0x41, 0xC9, 7 }.CopyTo(image, 16 + 0x142);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games[1].Trainer.Span[3], Is.EqualTo(0x44));
    }

    [Test]
    public void mapper_141_should_unpack_graphics_with_the_bit_from_the_staged_register()
    {
        // Arrange
        var image = Menu();
        Array.Resize(ref image, 16 + 8 * 16384 + 32 * 8192);
        image[5] = 32;
        image[16 + 8 * 16384 + 32768 * 4] = 128;
        byte[] prefix = [0xA6, 0x44, 0x8E, 0xFF, 2, 0xBD, 4, 0x83, 0x8D, 0xFE, 2];
        prefix.CopyTo(image, 16 + 0x200 - prefix.Length);
        new byte[] { 2, 0, 1, 2, 2, 3, 2, 4 }.CopyTo(image, 16 + 0x300);
        byte[] setup = [0xAC, 0xFF, 2, 0xA9, 6, 0x8D, 0, 0x41, 0xAD, 0xFE, 2, 0x4A, 0x8D, 1, 0x41,
            0x2A, 0x2A, 0x2A, 0x2A, 0x29, 8, 0xA2, 4, 0x8E, 0, 0x41, 0x19, 0, 0x83, 0x4A, 0x8D, 1, 0x41,
            0xA9, 7, 0x8D, 0, 0x41, 0xB9, 6, 0x83, 0x8D, 1, 0x41,
            0xA9, 5, 0x8D, 0, 0x41, 0xB9, 2, 0x83, 0x8D, 1, 0x41, 0x6C, 0xFE, 0xFF];
        setup.CopyTo(image, 16 + 0x400);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 32, 128 }));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x45, 0xCA }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_141_should_keep_the_adjacent_program_with_matching_bank_switch_subroutines()
    {
        // Arrange
        var image = Menu();
        byte[] calls = [0xA9, 5, 0x8D, 0, 0x41, 0xA9, 1, 0x8D, 1, 0x41, 0x60,
            0xA9, 5, 0x8D, 0, 0x41, 0xA9, 0, 0x8D, 1, 0x41, 0x60];
        calls.CopyTo(image, 16 + 39);
        calls.CopyTo(image, 16 + 32768 + 39);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(games[0].ProgramRom.Span[0], Is.Zero);
        Assert.That(games[0].ProgramRom.Span[32768], Is.EqualTo(4));
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x51, 0xA5 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_141_should_reject_an_unusable_selected_vector()
    {
        // Arrange
        var image = Menu();
        image[16 + 2 * 32768 - 3] = 0;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }
}
