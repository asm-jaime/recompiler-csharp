using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SharedCursorTests : BoardFixture
{
    private const int Row = 16 + 0x4100;
    private const int Column = 16 + 5 * 16384 + 0x200;

    [Test]
    public void sachen_shared_menu_should_start_each_distinct_state_and_preserve_both_program_banks()
    {
        // Arrange
        var image = Rows(150);
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);
        var alternate = new CartridgeSplitter().Split(Rows(243));

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        Assert.That(alternate, Has.Length.EqualTo(5));
        for (byte index = 0; index < games.Length; index++)
        {
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(150));
            Assert.That(card.ProgramRom.Length, Is.EqualTo(65536));
            Assert.That(card.CharacterRom.Length, Is.EqualTo(65536));
            Assert.That(card.ResetVector, Is.EqualTo(0x8100));
            Assert.That(games[index].AsSpan(Row, 8).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, index, 0x8D, 2, 7, 0x4C, 0x62, 0xC1 }));
            Assert.That(games[index].AsSpan(Row + 98, 4).SequenceEqual(original.AsSpan(Row + 98, 4)), Is.True);
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
            Assert.That(NromCartridge.FromINes(alternate[index]).MapperNumber, Is.EqualTo(243));
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void sachen_shared_menu_should_validate_the_cursor_wrap_table_extent_and_distinct_destinations()
    {
        // Arrange
        var image = Rows(150);
        var wrongCounter = image.ToArray();
        wrongCounter[Row + 43] = 0x30;
        var unrelated = image.ToArray();
        unrelated[Row + 99] = 4;
        var duplicate = image.ToArray();
        duplicate[Row + 0x84] = 1;
        var outside = image.ToArray();
        outside[Row + 102] = 0xFF;
        outside[Row + 103] = 0xFF;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { wrongCounter, unrelated, duplicate, outside }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void serial_columns_should_choose_the_first_mode_of_each_game_and_keep_shared_saves()
    {
        // Arrange
        var image = Columns();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        for (byte index = 0; index < games.Length; index++)
        {
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(1));
            Assert.That(card.BatteryBacked, Is.True);
            Assert.That(card.ProgramRom.Length, Is.EqualTo(131072));
            Assert.That(card.ResetVector, Is.EqualTo(0xE000));
            Assert.That(games[index].AsSpan(Column, 8).ToArray(),
                Is.EqualTo(new byte[] { 0xA0, (byte)(3 * index), 0x8C, 0x34, 0x7E, 0x4C, 0x1E, 0x82 }));
            Assert.That(games[index].AsSpan(Column + 30, 12).SequenceEqual(original.AsSpan(Column + 30, 12)), Is.True);
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void serial_columns_should_check_both_switches_the_shared_cursor_and_the_launch_call()
    {
        // Arrange
        var image = Columns();
        var noColumn = image.ToArray();
        noColumn[Column + 114] = 2;
        var noEntry = image.ToArray();
        noEntry[Column + 37] = 0;
        var unrelated = image.ToArray();
        unrelated[Column + 133] = 0x35;
        var noReturn = image.ToArray();
        noReturn[Column + 139] = 2;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { noColumn, noEntry, unrelated, noReturn }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    private byte[] Rows(int board)
    {
        var image = Image(board, 4, 8);
        foreach (var offset in new[] { 16, 16 + 32768 })
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 32764), 0x8100);
            byte[] reset = [0x78, 0xD8, 0xA2, 0xFF, 0x9A];
            reset.CopyTo(image, offset + 256);
        }
        byte[] next = [0xA5, 8, 0x29, 0x20, 0xF0, 82];
        next.CopyTo(image, Row);
        byte[] wrap = [0xEE, 2, 7, 0xAD, 2, 7, 0xC9, 5, 0x90, 5, 0xA9, 0, 0x8D, 2, 7];
        wrap.CopyTo(image, Row + 36);
        byte[] start = [0xA5, 8, 0x29, 0x10, 0xF0, 249, 0xA5, 0x11, 0xF0, 245, 0xAE, 2, 7, 0xBD, 0x80,
            0xC1, 0x85, 0x23, 0xE6, 0x24, 0xA9, 0, 0x85, 0, 0x85, 0x34, 0x85, 0x35, 0x85, 0x11, 0x60];
        start.CopyTo(image, Row + 88);
        byte[] entries = [1, 2, 5, 9, 4];
        entries.CopyTo(image, Row + 0x80);
        return image;
    }

    private byte[] Columns()
    {
        var image = Image(1, 8, 0);
        image[6] |= 2;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(image.Length - 4), 0xE000);
        byte[] input = [0x24, 0xFA, 0x10, 12, 0xAC, 0x34, 0x7E, 0xC0, 3, 0x90, 110, 0xD0, 23, 0x4C, 0x8F, 0x82,
            0x20, 0, 0xC1, 0x20, 0, 0x8C, 0xAC, 0x34, 0x7E, 0xA5, 9, 0x4A, 0x90, 12,
            0, 0x30, 0xE0, 0x20, 0, 0x8C, 0x20, 0x95, 0x82, 0x90, 171, 0x60];
        input.CopyTo(image, Column);
        byte[] left = [0xC0, 3, 0x90, 10, 0x98, 0x38, 0xE9, 3, 0x8D, 0x34, 0x7E, 0x4C, 0xF4, 0x81];
        left.CopyTo(image, Column + 107);
        byte[] right = [0xC0, 3, 0xF0, 12, 0xB0, 13, 0x98, 0x18, 0x69, 3, 0x8D, 0x34, 0x7E,
            0x4C, 0xF4, 0x81];
        right.CopyTo(image, Column + 127);
        byte[] modes = [0xAC, 0x34, 0x7E, 0xC0, 3, 0x90, 15, 0xF0, 10, 0xC0, 4, 0xF0, 3,
            0x4C, 0x10, 0x93, 0x4C, 0x20, 0x93, 0x4C, 0x30, 0x93];
        modes.CopyTo(image, Column + 149);
        return image;
    }
}
