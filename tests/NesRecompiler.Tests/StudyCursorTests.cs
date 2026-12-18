using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class StudyCursorTests : BoardFixture
{
    private const int Bank = 32768;
    private const int Menu = 16;
    private const int Table = Menu + 0x22A;

    [Test]
    public void study_cursor_should_keep_one_application_page_and_the_dispatch_routines_in_each_game()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);
        var cards = games.Select(data => NromCartridge.FromINes(data)).ToArray();

        // Assert
        Assert.That(cards, Has.Length.EqualTo(4));
        Assert.That(cards.All(game => game.MapperNumber == 241 && game.ProgramRom.Length == Bank * 2), Is.True);
        Assert.That(cards.Select(game => game.ProgramRom.Span[Bank + 8192]), Is.EqualTo(new[] { 9, 13, 13, 9 }));
        for (byte choice = 0; choice < cards.Length; choice++)
        {
            var program = cards[choice].ProgramRom.Span;
            Assert.That(program.Slice(12, 10).ToArray(),
                Is.EqualTo(new byte[] { 0x20, 0, 0x81, 0xA9, choice, 0x85, 3, 0x4C, 0, 5 }));
            Assert.That(program[Table - 16 + choice], Is.EqualTo(1));
            Assert.That(program.Slice(0x21A, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, 0x80 }));
            Assert.That(program.Slice(0x227, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, 0x80 }));
            Assert.That(program[Bank], Is.EqualTo(0xA5));
            Assert.That(new CartridgeSplitter().Split(games[choice]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void study_cursor_should_require_an_installed_launcher_count_and_a_matching_dispatch_for_every_choice()
    {
        // Arrange
        var image = Collection();
        var noSetup = image.ToArray();
        noSetup[Menu + 12] = 0;
        var outside = image.ToArray();
        outside[Table + 2] = 4;
        var wrongChoice = image.ToArray();
        wrongChoice[Menu + 3 * Bank + 7] = 5;
        var wrongCursor = image.ToArray();
        wrongCursor[Menu + 0x206] = 1;
        var count = image.ToArray();
        count[Menu + 0x43] = 4;
        var recursive = image.ToArray();
        recursive[Menu + 2 * Bank + 0x7FFD] = 0x81;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { noSetup, outside, wrongChoice, wrongCursor, count, recursive }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(invalid.All(children => children.Length == 0), Is.True);
    }

    private byte[] Collection()
    {
        var image = Image(241, 8, 0);
        byte[] reset = [0x78, 0xD8, 0xA9, 0x10, 0x8D, 0, 0x20, 0xA9, 0, 0x8D, 1, 0x20,
            0x20, 0, 0x81, 0xA9, 0x10, 0x8D, 0, 0x20, 0x85, 4];
        reset.CopyTo(image, Menu);
        byte[] cursor = [0xA5, 3, 0xC9, 3, 0x90, 6, 0xA9, 0, 0x85, 3, 0xF0, 2, 0xE6, 3];
        cursor.CopyTo(image, Menu + 64);
        byte[] install = [0xA0, 0, 0xB9, 0, 0x82, 0x99, 0, 5, 0xC8, 0xC0, 16, 0x90, 0xF5,
            0xA0, 0, 0xB9, 16, 0x82, 0x99, 16, 5, 0xC8, 0xC0, 16, 0x90, 0xF5,
            0xA0, 0, 0xB9, 29, 0x82, 0x99, 32, 5, 0xC8, 0xC0, 16, 0x90, 0xF5, 0x60];
        install.CopyTo(image, Menu + 256);
        byte[] launcher = [0xA9, 16, 0x8D, 0, 0x20, 0xA4, 3, 0xB9, 0x2A, 0x82, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF,
            0xA9, 16, 0x8D, 0, 0x20, 0xA9, 0, 0x8D, 0, 0x80, 0x4C, 0x60, 0x80,
            0xA9, 16, 0x8D, 0, 0x20, 0xA9, 0, 0x8D, 0, 0x80, 0x4C, 0x20, 0xC0, 2, 3, 3, 2];
        launcher.CopyTo(image, Menu + 512);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + Bank - 4), 0x8000);
        for (var bank = 2; bank < 4; bank++)
        {
            byte[] code = [0xA5, 3, 0xC9, (byte)(bank - 2), 0xF0, 7, 0xC9, (byte)(5 - bank), 0xF0, 3,
                0x4C, 16, 5, 0x78, 0xD8, 0xA9, 16, 0x8D, 0, 0x20];
            code.CopyTo(image, Menu + bank * Bank);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + (bank + 1) * Bank - 4), 0x8000);
        }
        return image;
    }
}
