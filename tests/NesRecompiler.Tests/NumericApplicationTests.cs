using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class NumericApplicationTests : BoardFixture
{
    private const int Menu = 16 + 3 * 32768;
    private const int Choices = Menu + 0x310;

    [Test]
    public void numeric_application_menu_should_start_each_digit_in_the_selected_high_bank()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        for (var index = 0; index < games.Length; index++)
        {
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(15));
            Assert.That(card.ResetVector, Is.EqualTo(0xF400));
            Assert.That(games[index].AsSpan(Choices + 3, 7).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, (byte)(49 + index), 0x85, 0x44, 0xEA, 0xA5, 0x44 }));
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void numeric_application_menu_should_require_the_bank_switch_range_and_distinct_in_range_branches()
    {
        // Arrange
        var image = Collection();
        var badBank = image.ToArray();
        badBank[16 + 0x7400 + 32] = 2;
        var badCopy = image.ToArray();
        badCopy[Menu + 0x7400 + 5] = 0;
        var repeated = image.ToArray();
        repeated[Choices + 23] = 49;
        var wrongEnd = image.ToArray();
        wrongEnd[Choices + 15] = 51;
        var partial = image.ToArray();
        partial[Choices + 2] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { badBank, badCopy, repeated, wrongEnd, partial }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    private byte[] Collection()
    {
        var image = Image(15, 8, 0);
        byte[] loader = [0x78, 0xD8, 0xA2, 0, 0xBD, 0x12, 0xF4, 0x9D, 0, 6, 0xE8, 0xE0, 48, 0x90, 0xF5,
            0x4C, 0, 6, 0xA9, 0xFF, 0x8D, 0, 0xC0, 0xA9, 12, 0x8D, 0, 0x80, 0x8D, 0, 0xA0,
            0xA9, 6, 0x8D, 0, 0xE0, 0x6C, 0xFC, 0xFF];
        loader.CopyTo(image, 16 + 0x7400);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32764), 0xF400);
        loader.CopyTo(image, Menu + 0x7400);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + 32764), 0xF400);
        byte[] start = [0x4C, 6, 0x80];
        start.CopyTo(image, Menu + 0x7400 + 36);
        byte[] choices = [0x20, 0x60, 0x89, 0x20, 0, 0x9B, 0xB0, 0xF8, 0xA5, 0x44,
            0xC9, 49, 0x90, 64, 0xC9, 54, 0xB0, 60, 0xC9, 49, 0xF0, 55, 0xC9, 51, 0xF0, 48,
            0xC9, 52, 0xF0, 34, 0xC9, 50, 0xD0, 18];
        choices.CopyTo(image, Choices);
        return image;
    }
}
