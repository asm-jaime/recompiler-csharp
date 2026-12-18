using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class KeyboardCursorTests : BoardFixture
{
    private const int Poll = 16 + 0x100;
    private const int Dispatch = 16 + 0x300;
    private const int Table = 16 + 0x400;

    [Test]
    public void enter_should_dispatch_every_valid_cursor_even_when_choices_share_a_default_branch()
    {
        // Arrange
        var image = Arrows();
        var high = image.ToArray();
        high[Table + 76 + 3]--;
        var broken = image.ToArray();
        broken[Poll + 56]--;
        var badCursor = image.ToArray();
        badCursor[Dispatch + 1]++;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { high, broken, badCursor }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(8));
        CheckLaunch(games, 1, 0x11, 0x8300);
        Assert.That(invalid.All(result => result.Length == 0), Is.True);
    }

    [Test]
    public void lower_case_letters_should_preserve_shared_pointer_targets_and_the_selected_index()
    {
        // Arrange
        var image = Alphabet();
        var invalid = image.ToArray();
        invalid[Table + 11] = 0;
        var limit = image.ToArray();
        limit[Poll + 55]--;
        var detached = image.ToArray();
        detached[Dispatch + 29]--;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { invalid, limit, detached }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        CheckLaunch(games, 97, 0x25, 0x8120);
        Assert.That(rejected.All(result => result.Length == 0), Is.True);
    }

    [Test]
    public void sprite_cursor_should_keep_one_selection_per_position_including_the_default()
    {
        // Arrange
        var image = Sprites();
        var wrong = image.ToArray();
        wrong[Table + 21 + 15] = 1;
        var branch = image.ToArray();
        branch[Dispatch + 29] = 1;
        var flag = image.ToArray();
        flag[Poll + 6]--;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { wrong, branch, flag }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        CheckLaunch(games, 1, 0x16, 0x810A);
        Assert.That(rejected.All(result => result.Length == 0), Is.True);
    }

    [Test]
    public void cursor_games_should_skip_the_confirm_prompt_before_reaching_the_automatic_choice()
    {
        // Arrange
        var arrows = Arrows();
        var sprites = Sprites();
        byte[] flag = [0xA9, 170, 0x8D, 0xAA, 0x7F, 0x4C, 3, 0x80, 0x8D, 0x17, 0x40, 0xAD, 0xAA, 0x7F,
            0xC9, 170, 0xD0, 3, 0x4C, 0x60, 0x80, 0x4C, 0xB0, 0x80];
        flag.CopyTo(arrows, 16 + 0x900);
        BinaryPrimitives.WriteUInt16LittleEndian(arrows.AsSpan(16 + 32768 - 4), 0x8900);
        byte[] enter = [0xA5, 0x30, 0xC9, 13, 0xD0, 3, 0x4C, 0x80, 0x80, 0x4C, 0x20, 0x80];
        enter.CopyTo(sprites, 16 + 60);
        new byte[] { 0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20 }.CopyTo(sprites, 16 + 0x80);

        // Act
        var cursor = new CartridgeSplitter().Split(arrows);
        var choices = new CartridgeSplitter().Split(sprites);

        // Assert
        Assert.That(cursor, Has.Length.EqualTo(8));
        Assert.That(choices, Has.Length.EqualTo(6));
        Assert.That(cursor.All(game => game.AsSpan(16 + 0x912, 3) is [0x4C, 0xB0, 0x80]), Is.True);
        Assert.That(choices.All(game => game.AsSpan(16 + 64, 2) is [0xEA, 0xEA]), Is.True);
    }

    [Test]
    public void sprite_cursor_should_allow_a_vblank_wait_at_the_confirmed_menu_entry()
    {
        // Arrange
        var image = Sprites();
        byte[] enter = [0xA5, 0x29, 0xC9, 13, 0xD0, 3, 0x4C, 0x70, 0x80, 0x4C, 0x24, 0x80];
        enter.CopyTo(image, 16 + 0x50);
        byte[] resume = [0x20, 0xB0, 0x80, 0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20];
        resume.CopyTo(image, 16 + 0x70);
        byte[] delay = [0xAD, 2, 0x20, 0x10, 251, 0xE6, 0x19, 0xA5, 0x19, 0xC9, 12,
            0xD0, 1, 0x60, 0x4C, 0xB0, 0x80];
        delay.CopyTo(image, 16 + 0xB0);
        var invalid = image.ToArray();
        invalid[16 + 0xB1]++;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var intact = new CartridgeSplitter().Split(invalid);

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(intact, Has.Length.EqualTo(6));
        Assert.That(games.All(game => game.AsSpan(16 + 0x54, 2) is [0xEA, 0xEA]), Is.True);
        Assert.That(intact.All(game => game.AsSpan(16 + 0x54, 2) is [0xD0, 3]), Is.True);
    }

    private void CheckLaunch(byte[][] games, int first, byte cursor, int target)
    {
        for (var index = 0; index < games.Length; index++)
        {
            var child = NromCartridge.FromINes(games[index]);
            Assert.That(child.MapperNumber, Is.EqualTo(241));
            Assert.That(child.ResetVector, Is.EqualTo(0x8000));
            Assert.That(games[index].AsSpan(Poll, 7).ToArray(), Is.EqualTo(new byte[]
                { 0xA9, (byte)(first + index), 0x85, cursor, 0x4C, (byte)target, (byte)(target >> 8) }));
            Assert.That(new CartridgeSplitter().Split(games[index]), Is.Empty);
        }
    }

    private byte[] Board()
    {
        var image = Image(241, 8, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0x8000);
        return image;
    }

    private byte[] Arrows()
    {
        var image = Board();
        byte[] poll = [0x20, 0, 0x85, 0x90, 18, 0x4C, 0, 0x81, 0x4C, 0, 0x83,
            0x20, 0, 0x86, 0x20, 0, 4, 0x20, 0, 0x87, 0x4C, 0, 0x88, 0xA5, 0x20,
            0xC9, 5, 0xD0, 3, 0x4C, 0, 0x84, 0xC9, 24, 0xD0, 3, 0x4C, 76, 0x84,
            0xC9, 4, 0xD0, 3, 0x4C, 0, 0x88, 0xC9, 19, 0xD0, 3, 0x4C, 32, 0x88,
            0xC9, 13, 0xF0, 207, 0x4C, 0, 0x81];
        poll.CopyTo(image, Poll);
        byte[] dispatch = [0xA5, 0x11, 0xC9, 1, 0xD0, 3, 0x4C, 0, 0x89, 0xC9, 2, 0xD0, 3, 0x4C, 0, 0x90,
            0xC9, 5, 0xD0, 3, 0x4C, 0, 0x8B, 0xC9, 8, 0xD0, 3, 0x4C, 0, 0x8A, 0xC9, 4, 0xF0, 249, 0x4C, 0, 0x8C];
        dispatch.CopyTo(image, Dispatch);
        byte[] up = [0xA5, 0x11, 0xC9, 1, 0xD0, 20, 0xA9, 8, 0x85, 0x11];
        byte[] down = [0xA5, 0x11, 0xC9, 8, 0xD0, 20, 0xA9, 1, 0x85, 0x11];
        up.CopyTo(image, Table);
        down.CopyTo(image, Table + 76);
        return image;
    }

    private byte[] Alphabet()
    {
        var image = Board();
        byte[] poll = [0x20, 0, 0x85, 0x20, 0, 0x86, 0xD0, 10, 0xA5, 0x18, 0xD0, 9, 0xA5, 0x19, 0xD0, 83, 0xF0, 238];
        poll.CopyTo(image, Poll);
        byte[] range = [0xA5, 0x25, 0xC9, 97, 0x90, 4, 0xC9, 103, 0x90, 3, 0x4C, 0, 0x81, 0x38,
            0xE9, 97, 0x85, 0x11, 0x4C, 0, 0x83, 0xA5, 0x16, 0xD0, 3, 0x4C, 0, 0x81,
            0xA5, 0x16, 0xC9, 7, 0x90, 3, 0x4C, 0, 0x81, 0xA5, 0x16, 0x38, 0xE9, 1, 0x85, 0x11];
        range.CopyTo(image, Poll + 32);
        byte[] dispatch = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40, 0xA5, 0, 0xF0, 3,
            0x4C, 0, 0x85, 0xA5, 0x11, 0x0A, 0xA8, 0xB9, 0, 0x84, 0x85, 0x61, 0xB9, 1, 0x84,
            0x85, 0x62, 0x6C, 0x61, 0];
        dispatch.CopyTo(image, Dispatch);
        for (var index = 0; index < 6; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Table + index * 2), (ushort)(0x8700 + 8 * (index % 4)));
        }
        return image;
    }

    private byte[] Sprites()
    {
        var image = Board();
        byte[] poll = [0xA5, 0x12, 0xF0, 3, 0x4C, 10, 0x81, 0x4C, 0, 0x80, 0x20, 0, 0x83];
        poll.CopyTo(image, Poll);
        byte[] dispatch = [0xA9, 0, 0x8D, 0x15, 0x40, 0xA0, 0, 0xA9, 0, 0x99, 0, 0x40, 0xC8, 0xC0, 20, 0xD0, 246,
            0xA5, 0x16, 0xC9, 1, 0xD0, 5, 0xA9, 0x47, 0x20, 0, 0x88,
            0xC9, 3, 0xD0, 5, 0xA9, 0x46, 0x20, 0, 0x88, 0xC9, 2, 0xD0, 5, 0xA9, 0x48, 0x20, 0, 0x88,
            0xC9, 4, 0xD0, 18, 0xA9, 3, 0x8D, 4, 6, 0xA9, 8, 0x8D, 2, 6, 0xA9, 128, 0x8D, 3, 6, 0x4C, 0, 0x85,
            0xC9, 6, 0xD0, 18, 0xA9, 5, 0x8D, 4, 6, 0xA9, 0, 0x8D, 2, 6, 0xA9, 144, 0x8D, 3, 6, 0x4C, 0, 0x85];
        dispatch.CopyTo(image, Dispatch);
        for (byte index = 1; index <= 6; index++)
        {
            var position = Table + 21 * (index - 1);
            byte[] row = [0xC9, index, 0xD0, 17, 0xA9, 0x28, 0x8D, 0, 2, 0xA9, 0x10, 0x8D, 3, 2,
                0xA9, index, 0x85, 0x16, 0x4C, 0, 0x85];
            if (index == 6)
            {
                row[4..18].CopyTo(image, position);
                image[position + 14] = 0x60;
                break;
            }
            row.CopyTo(image, position);
        }
        return image;
    }
}
