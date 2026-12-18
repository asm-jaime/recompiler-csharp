using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndirectStoreSplitTests : BoardFixture
{
    [Test]
    public void truncated_mapper_228_should_keep_only_launchers_with_complete_graphics()
    {
        // Arrange
        var image = Menu();
        var expected = new CartridgeSplitter().Split(image);
        var partial = image[..^512];

        // Act
        var games = new CartridgeSplitter().Split(partial);

        // Assert
        Assert.That(expected, Has.Length.EqualTo(3));
        Assert.That(games, Is.EqualTo(expected[..2]));
        Assert.That(games.All(game => new CartridgeSplitter().Split(game).Length == 0), Is.True);
    }

    [Test]
    public void truncated_mapper_228_should_check_graphics_switched_after_launch()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 2, 0x8D, 0x82, 0x80, 0x60 }.CopyTo(image, 16 + 2 * 16384 + 0x30);
        var full = new CartridgeSplitter().Split(image);
        var throughBankTen = image[..(16 + 8 * 16384 + 11 * 8192)];

        // Act
        var games = new CartridgeSplitter().Split(throughBankTen);
        Action incomplete = () => new CartridgeSplitter().Split(throughBankTen[..^1]);
        Action missingProgram = () => new CartridgeSplitter().Split(image[..(16 + 8 * 16384 - 1)]);

        // Assert
        Assert.That(games, Is.EqualTo(full[..2]));
        Assert.That(incomplete, Throws.TypeOf<InvalidDataException>());
        Assert.That(missingProgram, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_228_should_follow_a_consistent_shift_in_repeated_switch_stubs_and_omit_the_broken_page()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x885] = 2;
        for (var page = 0; page < 4; page++)
        {
            var offset = 16 + page * 32768;
            new byte[] { 0x4C, 0x22, 0x80, 0xEA, 0xEA, 0xEA }.CopyTo(image, offset);
            new byte[] { 6, 0x80, 0xD8, 0xFF, 6, 0x80 }.CopyTo(image, offset + 32762);
        }
        var full = new CartridgeSplitter().Split(image);
        var missing = 16 + 32768 + 700;
        byte[] damaged = [.. image[..missing], .. image[(missing + 1)..^511]];
        var ambiguous = damaged.ToArray();
        ambiguous[16 + 3 * 32768 - 1]++;

        // Act
        var games = new CartridgeSplitter().Split(damaged);
        Action inconsistent = () => new CartridgeSplitter().Split(ambiguous);

        // Assert
        Assert.That(full, Has.Length.EqualTo(3));
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(games[0], Is.EqualTo(full[2]));
        Assert.That(inconsistent, Throws.TypeOf<InvalidDataException>());
    }

    private byte[] Menu()
    {
        var image = Image(228, 8, 16);
        byte[] controls = [0xA5, 0x33, 0xA0, 1, 0xA6, 0x32, 0xE0, 2, 0xF0, 2, 0xA0, 2, 0xC9, 0, 0xD0, 2, 0x84, 0x33];
        controls.CopyTo(image, 16 + 0x380);
        byte[] launch = [0xA5, 0x32, 0xC9, 1, 0xD0, 10, 0xA9, 0x60, 0x85, 0, 0xA9, 0x88, 0x85, 1, 0xD0, 8,
            0xA9, 0x84, 0x85, 0, 0xA9, 0x88, 0x85, 1,
            0xA6, 0x33, 0xF0, 16, 0x18, 0xA9, 18, 0x65, 0, 0x85, 0, 0xA9, 0, 0x65, 1, 0x85, 1,
            0xCA, 0x10, 0xEE, 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 18, 0x90, 0xF6];
        launch.CopyTo(image, 16 + 0x410);
        var pointer = 16 + 0x84E;
        foreach (var (bank, choice, value) in new[] { (0x8181, 0, 2), (0x8082, 0, 1), (0x8082, 1, 1), (0xA103, 0, 3) })
        {
            byte[] start = [0xA9, (byte)bank, 0x85, 0xFE, 0xA9, (byte)(bank >> 8), 0x85, 0xFF,
                0xA9, (byte)choice, 0x8D, 0xFF, 7, 0xA9, (byte)value, 0x4C, 0x22, 0x80];
            start.CopyTo(image, pointer);
            pointer += start.Length;
        }
        foreach (var page in new[] { 0, 2, 4, 6 })
        {
            new byte[] { 0xA0, 0, 0x91, 0xFE, 0xEA, 0x4C, 0x30, 0x80 }.CopyTo(image, 16 + page * 16384 + 0x22);
        }
        return image;
    }

    [Test]
    public void mapper_228_should_use_the_referenced_categories_excluding_the_intro()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 4, 8 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.All.EqualTo(32768));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 72, 72, 120 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.All.EqualTo(8192));
        Assert.That(games.Select(game => game.Trainer.Span[9]), Is.EqualTo(new[] { 0, 1, 0 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
    }

    [Test]
    public void mapper_228_should_enter_the_switch_stub_with_the_selected_values()
    {
        // Arrange
        var image = Menu();

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[1]);

        // Assert
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.MapperNumber, Is.EqualTo(228));
        Assert.That(game.Trainer.Span[..18].ToArray(), Is.EqualTo(image[(16 + 0x872)..(16 + 0x884)]));
    }

    [Test]
    public void mapper_228_should_keep_graphics_selected_later_by_the_same_program()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 2, 0x8D, 0x82, 0x80, 0x60 }.CopyTo(image, 16 + 2 * 16384 + 0x30);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[0]);
        var console = DendyConsole.PowerOn(game);
        console.Write(0x8082, 1);
        var first = Video(console, 0);
        console.Write(0x8082, 2);
        var second = Video(console, 0);

        // Assert
        Assert.That(first, Is.EqualTo(72));
        Assert.That(second, Is.EqualTo(80));
    }

    [Test]
    public void mapper_228_should_reject_a_missing_bank_switch()
    {
        // Arrange
        var image = Menu();
        image[16 + 4 * 16384 + 0x24] = 0;

        // Act
        Action split = () => new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }
}
