using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class KeyboardChoiceTests : BoardFixture
{
    private const int Bank = 32768;
    private const int Poll = 16 + 0x100;

    [Test]
    public void study_menu_should_submit_each_key_to_the_shared_dispatcher_before_banking()
    {
        // Arrange
        var digits = Keys(241, 48);
        var letters = Keys(15, 65);
        var original = digits.ToArray();

        // Act
        var numbers = new CartridgeSplitter().Split(digits);
        var keys = new CartridgeSplitter().Split(letters);

        // Assert
        Assert.That(numbers, Has.Length.EqualTo(6));
        Assert.That(keys, Has.Length.EqualTo(6));
        for (var index = 0; index < numbers.Length; index++)
        {
            var card = NromCartridge.FromINes(numbers[index]);
            Assert.That(card.MapperNumber, Is.EqualTo(241));
            Assert.That(card.ProgramRom.Length, Is.EqualTo(Bank * 4));
            Assert.That(numbers[index].AsSpan(Poll, 7).ToArray(), Is.EqualTo(new byte[]
                { 0xA9, (byte)(48 + index), 0x85, 0x23, 0x4C, 0x1F, 0x81 }));
            Assert.That(keys[index][Poll + 1], Is.EqualTo(65 + index));
            Assert.That(NromCartridge.FromINes(keys[index]).MapperNumber, Is.EqualTo(15));
            Assert.That(new CartridgeSplitter().Split(numbers[index]), Is.Empty);
        }
        Assert.That(digits, Is.EqualTo(original));
    }

    [Test]
    public void study_menu_should_require_the_poll_target_sorted_bounds_and_ram_argument()
    {
        // Arrange
        var image = Keys(241, 48);
        var poll = image.ToArray();
        poll[Poll + 4]++;
        var range = image.ToArray();
        range[Poll + 38] = 48;
        var destination = image.ToArray();
        destination[Poll + 65] = 0x40;
        var invalid = image.ToArray();
        invalid[Poll + 31] = 0x8D;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { poll, range, destination, invalid }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(rejected.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void key_branches_should_keep_the_first_letter_in_the_accumulator_before_the_comparisons()
    {
        // Arrange
        var image = Branches();
        var detached = image.ToArray();
        detached[Poll + 7] = 0;
        var gap = image.ToArray();
        gap[Poll + 29]++;
        var invalid = image.ToArray();
        invalid[Poll + 21] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { detached, gap, invalid }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        for (var index = 0; index < games.Length; index++)
        {
            Assert.That(games[index].AsSpan(Poll, 7).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, (byte)(65 + index), 0x85, 5, 0xEA, 0xA5, 5 }));
        }
        Assert.That(rejected.All(selection => selection.Length == 0), Is.True);
    }

    [Test]
    public void letter_grid_should_validate_the_permutation_before_the_ordinal_dispatch()
    {
        // Arrange
        var image = Grid();
        var duplicate = image.ToArray();
        duplicate[16 + 0x402] = 3;
        var invalid = image.ToArray();
        invalid[Poll + 42] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var repeated = new CartridgeSplitter().Split(duplicate);
        var unlinked = new CartridgeSplitter().Split(invalid);

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(games[4].AsSpan(Poll, 7).ToArray(), Is.EqualTo(new byte[]
            { 0xA9, 69, 0x85, 9, 0x4C, 11, 0x81 }));
        Assert.That(repeated, Is.Empty);
        Assert.That(unlinked, Is.Empty);
    }

    [Test]
    public void a_selected_key_should_not_split_the_banked_subroutines_again()
    {
        // Arrange
        var image = Keys(241, 48);
        for (var index = 1; index <= 2; index++)
        {
            byte[] copy = [0xA0, 0, 0xB9, 0, (byte)(0x84 + index), 0x99, 0, 6, 0xC8, 0xD0, 0xF7, 0x4C, 0, 6];
            copy.CopyTo(image, Poll + 0x60 + 16 * index);
            byte[] body = [0xA9, (byte)index, 0x8D, 0, 0x80, 0x4C, 0, 0x81];
            body.CopyTo(image, 16 + 0x400 + 256 * index);
        }

        // Act
        var games = new CartridgeSplitter().Split(image);
        var splitAgain = games.Select(game => new CartridgeSplitter().Split(game)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(splitAgain.All(selections => selections.Length == 0), Is.True);
    }

    [Test]
    public void automatic_keys_should_enter_the_warm_menu_without_waiting_for_a_title_key()
    {
        // Arrange
        var study = Keys(241, 48);
        var grid = Grid();
        var letters = Branches();
        byte[] intro = [0xA9, 90, 0x8D, 0xFD, 0x7F, 0xAD, 0xFF, 0x7F, 0xC9, 90, 0xF0, 26, 0x20, 0, 0x84];
        intro.CopyTo(study, 16 + 40);
        byte[] warm = [0xAD, 0xFF, 0x7F, 0xC9, 90, 0xF0, 35, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251];
        warm.CopyTo(grid, 16 + 40);
        byte[] resume = [0xAD, 0x20, 7, 0xC9, 64, 0xD0, 3, 0x4C, 0xA0, 0x80, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251];
        resume.CopyTo(letters, 16 + 40);
        byte[] enter = [0xA2, 255, 0x9A, 0xA2, 0, 0x8A, 0x95, 0, 0xE8, 0xD0, 251];
        enter.CopyTo(letters, 16 + 160);
        enter.CopyTo(grid, 16 + 160);
        new byte[] { 0x4C, 0xA0, 0x80 }.CopyTo(grid, 16 + 82);

        // Act
        var digits = new CartridgeSplitter().Split(study);
        var cell = new CartridgeSplitter().Split(grid);
        var key = new CartridgeSplitter().Split(letters);

        // Assert
        Assert.That(digits, Has.Length.EqualTo(6));
        Assert.That(cell, Has.Length.EqualTo(6));
        Assert.That(key, Has.Length.EqualTo(5));
        Assert.That(digits.All(game => game.AsSpan(16 + 45, 3) is [0xA9, 90, 0xEA]), Is.True);
        Assert.That(cell.All(game => game.AsSpan(16 + 40, 3) is [0xA9, 90, 0xEA]), Is.True);
        Assert.That(key.All(game => game.AsSpan(16 + 45, 2) is [0xEA, 0xEA]), Is.True);
    }

    private byte[] Base(int mapper)
    {
        var image = Image(mapper, 8, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + Bank - 4), 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(image.Length - 4), 0x8000);
        return image;
    }

    private byte[] Keys(int mapper, byte first)
    {
        var image = Base(mapper);
        byte[] code = [0x20, 0x20, 0x90, 0x90, 18, 0x20, 0x80, 0x82, 0x4C, 0, 0x81,
            0x20, 0x30, 0x84, 0x20, 0, 4, 0x20, 0x22, 0x86, 0x4C, 0, 0x88,
            0xA5, 0x23, 0xC9, 96, 0x90, 2, 0xE9, 32, 0xC9, first, 0x90, 221, 0xF0, 230, 0xC9, (byte)(first + 6),
            0xB0, 215, 0xC9, (byte)(first + 5), 0xF0, 55, 0xC9, (byte)(first + 3), 0xF0, 11,
            0xC9, (byte)(first + 1), 0xF0, 96, 0xC9, (byte)(first + 4), 0xD0, 6,
            0x4C, 0x12, 0x86, 0x4C, 0, 0x82, 0x8D, 0xFE, 0x7F, 0xA9, 0x55, 0x8D, 0xFA, 0x7F];
        code.CopyTo(image, Poll);
        return image;
    }

    private byte[] Branches()
    {
        var image = Base(241);
        byte[] code = [0x20, 0x1C, 0x80, 0xB0, 0xF8, 0xA5, 5, 0xC9, 27, 0xF0, 0xF2,
            0xC9, 97, 0x90, 3, 0x38, 0xE9, 32, 0x85, 1,
            0xC9, 65, 0xF0, 45, 0xC9, 66, 0xF0, 63, 0xC9, 67, 0xF0, 21,
            0xC9, 68, 0xF0, 17, 0xC9, 69, 0xF0, 21, 0xD0, 0xCC];
        code.CopyTo(image, Poll);
        return image;
    }

    private byte[] Grid()
    {
        var image = Base(241);
        byte[] code = [0xA9, 0xFF, 0x85, 9, 0x20, 0x0C, 0x80, 0xB0, 0xF7, 0xA4, 1, 0xA5, 9, 0xC9, 27, 0xF0, 239,
            0xC9, 13, 0xF0, 58, 0xC9, 65, 0x90, 29, 0xC9, 97, 0x90, 3, 0x38, 0xE9, 32,
            0xC9, 65, 0x90, 18, 0xC9, 71, 0xB0, 14, 0x38, 0xE9, 65, 0xA8, 0xB9, 0, 0x84, 0xA8, 0x4C, 0x70, 0x81];
        code.CopyTo(image, Poll);
        byte[] table = [0, 3, 1, 4, 2, 5];
        table.CopyTo(image, 16 + 0x400);
        byte[] start = [0x84, 0x10, 0xA5, 0x10, 0xC9, 0, 0xF0, 8, 0xC9, 1, 0xF0, 12];
        start.CopyTo(image, Poll + 0x70);
        return image;
    }
}
