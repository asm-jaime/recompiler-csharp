using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ResidentGameTests : BoardFixture
{
    private const int Fixed = 16 + 7 * 16384;
    private const int Table = 16 + 0x10220;

    [Test]
    public void mmc3_fragment_should_use_the_resident_game_entry_when_other_slots_reset_to_the_menu()
    {
        // Arrange
        var image = Fragment();
        var original = image.ToArray();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE100));
        Assert.That(games[0].Read(0xE100), Is.EqualTo(0x78));
        Assert.That(games[0].NmiVector, Is.EqualTo(0xE500));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(131072));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void mmc3_fragment_should_check_direct_and_indirect_handlers_and_reject_ambiguous_code()
    {
        // Arrange
        var image = Fragment();
        var unrelated = image.ToArray();
        unrelated[Table + 21] = 0;
        var menuOnly = image.ToArray();
        menuOnly[Table + 5] = 0x6C;
        var badStart = image.ToArray();
        badStart[Fixed + 0x2100] = 0;
        var recursive = image.ToArray();
        recursive[Table + 7] = 0xF1;
        var ambiguous = image.ToArray();
        image.AsSpan(Table, 8).CopyTo(ambiguous.AsSpan(Table + 32));
        ambiguous[Table + 39] = 0xE2;
        image.AsSpan(Fixed + 0x2100, 13).CopyTo(ambiguous.AsSpan(Fixed + 0x2200));

        // Act
        var games = Games(image);
        var rejected = new[] { unrelated, menuOnly, badStart, recursive, ambiguous }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void mmc3_fragment_should_follow_latch_writes_before_ram_protection_and_vector_copy()
    {
        // Arrange
        var image = Fragment();
        byte[] launches = [0xA9, 0x80, 0x8D, 1, 0xA0, 0x8E, 0, 0x60, 0xA9, 0, 0x8D, 1, 0xA0,
            0xAD, 0xFC, 0xFF, 0x85, 0x31, 0xAD, 0xFD, 0xFF, 0x85, 0x32, 0x6C, 0x31, 0,
            0xA9, 0x80, 0x8D, 1, 0xA0, 0x8E, 0, 0x60, 0xA9, 0, 0x8D, 1, 0xA0, 0x4C, 0, 0xE1];
        launches.CopyTo(image, Table);
        var broken = image.ToArray();
        broken[Table + 24] = 0x33;

        // Act
        var games = Games(image);
        var invalid = Games(broken);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100 }));
        Assert.That(invalid, Is.Empty);
    }

    [Test]
    public void mmc3_fragment_should_accept_padding_and_repeated_choices_for_the_same_target()
    {
        // Arrange
        var image = Fragment();
        byte[] launches = [0xA9, 0xF0, 0x8D, 0, 0x60, 0xA9, 0x40, 0x8D, 1, 0xA0,
            0xEA, 0xEA, 0xEA, 0x4C, 0, 0xE1, 0xA9, 0xF0, 0x8D, 0, 0x60, 0xEA, 0x6C, 0xFC, 0xFF,
            0xA9, 0xF0, 0x8D, 0, 0x60, 0xA5, 0, 0x8D, 0, 0xA0, 0x4C, 0, 0xE1];
        launches.CopyTo(image, Table);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100 }));
    }

    [Test]
    public void mmc3_fragment_should_separate_two_complete_halves_when_their_latch_selects_different_programs()
    {
        // Arrange
        var image = Image(4, 16, 32);
        byte[] handlers = [0xA9, 0, 0x8D, 0, 0x68, 0x6C, 0xFC, 0xFF,
            0xA9, 0xC9, 0x8D, 0, 0x68, 0x4C, 0, 0xE2];
        handlers.CopyTo(image, Table + 131072);
        byte[] start = [0x78, 0xD8, 0xA2, 0xFF, 0x9A];
        start.CopyTo(image, Fixed + 0x2100);
        start.CopyTo(image, Fixed + 131072 + 0x2200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 16380), 0xE100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 131072 + 16380), 0xF100);
        var badFirst = image.ToArray();
        badFirst[Fixed + 0x2100] = 0;
        var unrelated = image.ToArray();
        unrelated[Table + 131072 + 9] = 0;

        // Act
        var games = Games(image);
        var invalid = Games(badFirst);
        var other = Games(unrelated);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100, 0xE200 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 131072 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 16 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 128 }));
        Assert.That(invalid, Is.Empty);
        Assert.That(other, Is.Empty);
    }

    [Test]
    public void mmc3_fragment_should_require_both_copied_outer_latches_and_the_menu_return()
    {
        // Arrange
        var image = Fragment();
        byte[] routine = [0xA9, 0x12, 0x8D, 0x10, 0x50, 0xA9, 0x18, 0x8D, 0x11, 0x50,
            0xA9, 0x30, 0x8D, 0x12, 0x50, 0xA2, 6, 0xA0, 12, 0x8E, 0, 0x80, 0x8C, 1, 0x80,
            0xE8, 0xC8, 0x8E, 0, 0x80, 0x8C, 1, 0x80, 0x4C, 0, 0xE1];
        routine.CopyTo(image, Table);
        routine[6] = 0;
        routine[11] = 0;
        routine[35] = 0xF2;
        routine.CopyTo(image, Table + 48);
        byte[] back = [0x18, 0x8D, 0x11, 0x50, 0xA9, 0, 0x8D, 0x12, 0x50, 0x4C, 0, 0xFF];
        back.CopyTo(image, Fixed + 0x3200);
        var broken = image.ToArray();
        broken[Table + 48 + 11] = 0x30;
        var missing = image.ToArray();
        missing[Fixed + 0x3201] = 0;

        // Act
        var games = Games(image);
        var incomplete = Games(broken);
        var noReturn = Games(missing);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100 }));
        Assert.That(incomplete, Is.Empty);
        Assert.That(noReturn, Is.Empty);
    }

    [Test]
    public void mmc3_fragment_should_leave_a_single_game_starting_one_instruction_into_the_prologue_alone()
    {
        // Arrange
        var image = Fragment();
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 16380), 0xE101);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    [Test]
    public void mmc3_fragment_should_keep_battery_backed_ram_when_bypassing_the_latch()
    {
        // Arrange
        var image = Fragment();
        image[6] |= 2;
        var trainer = image.ToArray();
        trainer[6] |= 4;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var unsupported = new CartridgeSplitter().Split(trainer);

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(games[0][6], Is.EqualTo(image[6]));
        Assert.That(NromCartridge.FromINes(games[0]).ResetVector, Is.EqualTo(0xE100));
        Assert.That(unsupported, Is.Empty);
    }

    private byte[] Fragment()
    {
        var image = Image(4, 8, 16);
        byte[] menu = [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0xE0, 0xA9, 6, 0x8D, 0, 0x80,
            0xA9, 0x1A, 0x8D, 1, 0x80, 0x4C, 0, 0x92];
        byte[] first = [0xA9, 9, 0x8D, 0, 0x68, 0x4C, 0, 0xE1];
        byte[] second = [0xA9, 8, 0x8D, 0, 0x68, 0x6C, 0xFC, 0xFF];
        byte[] start = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20];
        menu.CopyTo(image, Fixed + 0x3100);
        start.CopyTo(image, Fixed + 0x2100);
        first.CopyTo(image, Table);
        second.CopyTo(image, Table + 16);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 16380), 0xF100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 16378), 0xE500);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
