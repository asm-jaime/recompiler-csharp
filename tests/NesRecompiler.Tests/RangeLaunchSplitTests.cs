using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RangeLaunchSplitTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(212, 8, 8);
        byte[] cursor = [0xA6, 0x18, 0xE8, 0x86, 0x18, 0xE0, 6, 0x90, 4, 0xA2, 0, 0x86, 0x18];
        cursor.CopyTo(image, 16 + 0x110);
        byte[] launch = [0x9D, 0, 0x80, 0x6C, 0, 0, 0xA9, 0, 0x85, 0x30, 0xA9, 0xC2, 0x85, 0x31, 0xA0, 0,
            0xB1, 0x30, 0x99, 0, 4, 0xC8, 0xC0, 6, 0xD0, 0xF6, 0xA9, 0, 0x8D, 0, 0x20, 0xA8, 0x99, 0, 1,
            0xC8, 0xD0, 0xFA, 0xA9, 0, 0x85, 0, 0xA9, 0xC0, 0x85, 1,
            0xA5, 0x18, 0xC9, 2, 0x90, 9, 0xF0, 15, 0xC9, 5, 0x90, 16, 0x4C, 0x70, 0xC2,
            0x20, 0x80, 0xC2, 0xA2, 1, 0x4C, 0, 4, 0xA2, 0x0A, 0x4C, 0, 4,
            0x4C, 0, 0xC3];
        launch.CopyTo(image, 16 + 0x200);
        new byte[] { 0xA9, 0x78, 0x85, 0, 0xA2, 5, 0x4C, 0, 4 }.CopyTo(image, 16 + 0x270);
        new byte[] { 0xA5, 0x18, 0xF0, 3, 0x4C, 0x89, 0xC2, 0xA9, 5, 0x60, 0x85, 0x49, 0x60 }
            .CopyTo(image, 16 + 0x280);
        new byte[] { 0xA5, 0x18, 0x38, 0xE9, 3, 0x8D, 0xFE, 5, 0xA2, 4, 0x4C, 0, 4 }
            .CopyTo(image, 16 + 0x300);
        new byte[] { 0x13, 0xD5 }.CopyTo(image, 16 + 8 * 16384 - 4);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_212_should_follow_ranges_equalities_and_out_of_line_launches()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 2, 2, 4, 8, 8, 10 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 8, 16, 32, 32, 40 }));
        Assert.That(games[2].ResetVector, Is.EqualTo(0xC000));
        Assert.That(games[2].VerticalMirroring, Is.False);
        Assert.That(games[5].ResetVector, Is.EqualTo(0xC078));
        Assert.That(games[4].Trainer.Span.IndexOf(new byte[] { 0x8D, 0xFE, 5 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_212_should_relocate_setup_branches_and_preserve_the_selection_byte()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0xA9, 0, 0x85, 0x18 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 1, 0x85, 0x18 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x89, 0xC2 }), Is.EqualTo(-1));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0, 0xC0 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper_212_should_follow_a_taken_branch_to_a_shared_launch_tail()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA2, 5, 0xD0, 0xCE }.CopyTo(image, 16 + 0x270);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[5].ResetVector, Is.EqualTo(0xC000));
        Assert.That(games[5].ProgramRom.Span[0], Is.EqualTo(10));
    }

    [Test]
    public void mapper_212_should_reject_a_selector_that_never_reaches_the_switch()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0x4C, 0x70, 0xC2 }.CopyTo(image, 16 + 0x270);

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    private byte[] PagedMenu()
    {
        var image = Image(212, 4, 4);
        new byte[] { 0xA5, 0x0B, 0x49, 4, 0x85, 0x0B, 0x4C, 0x20, 0xD0 }.CopyTo(image, 16 + 0x80);
        byte[] launch = [0xA2, 6, 0xBD, 0, 0xC3, 0x95, 0x20, 0xCA, 0x10, 0xF8,
            0x18, 0xA5, 0x0A, 0x65, 0x0B, 0xC9, 1, 0xB0, 8, 0xA2, 1, 0x8D, 0xFE, 5, 0x4C, 0x20, 0,
            0xA2, 2, 0xE9, 1, 0xC9, 2, 0x90, 0xF2, 0xE9, 2, 0xC9, 3, 0xB0, 6, 0x85, 0x85, 0xA2, 8,
            0xD0, 0xE9, 0xE9, 2, 0x85, 0x41, 0xA8, 0xB9, 0xF0, 0xC2, 0x85, 0x31, 0xA2, 11, 0xD0, 0xDB];
        launch.CopyTo(image, 16 + 0x200);
        new byte[] { 0, 17, 39 }.CopyTo(image, 16 + 0x2F0);
        new byte[] { 0x9D, 0, 0x80, 0x6C, 0xFE, 0xFF }.CopyTo(image, 16 + 0x300);
        for (var page = 1; page <= 4; page++)
        {
            new byte[] { 0xC0, 0xFB, (byte)page, 0xC0 }.CopyTo(image, 16 + page * 16384 - 4);
        }
        return image;
    }

    [Test]
    public void mapper_212_should_read_both_pages_and_use_the_interrupt_target_when_the_launcher_does()
    {
        // Arrange
        var image = PagedMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 2, 4, 4, 0, 0, 0, 6, 6 }));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 2, 0xC0 }), Is.GreaterThan(0));
        Assert.That(games[3].Trainer.Span.IndexOf(new byte[] { 0x85, 0x85 }), Is.GreaterThan(0));
        Assert.That(games[7].Trainer.Span.IndexOf(new byte[] { 0xA9, 39, 0x85, 0x31 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void mapper_212_should_count_additive_pages_and_retain_packed_start_options()
    {
        // Arrange
        var image = PagedMenu();
        new byte[] { 0x18, 0xA5, 0x0B, 0x69, 4, 0xC9, 9, 0x90, 2, 0xA9, 0, 0x85, 0x0B }
            .CopyTo(image, 16 + 0x80);
        byte[] option = [0xE9, 3, 0x48, 0x29, 0x3F, 0x8D, 0xC4, 1, 0x68, 0x4A, 0x4A, 0x4A, 0x4A,
            0x09, 3, 0x8D, 0xC0, 1, 0x8D, 0xC1, 1, 0xD8, 0x78, 0xA2, 0, 0x8D, 0, 0x20,
            0x8D, 1, 0x20, 0xCA, 0x9A, 0xA2, 11, 0xD0, 0xC4];
        option.CopyTo(image, 16 + 0x22F);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(12));
        Assert.That(games[11].Trainer.Span.IndexOf(new byte[] { 0x8D, 0xC4, 1 }), Is.GreaterThan(0));
    }
}
