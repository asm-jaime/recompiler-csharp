using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class PartialGroupTests : BoardFixture
{
    private const int Table = 16 + 0x11200;
    private const int End = 16 + 131072;

    [Test]
    public void hp_should_follow_the_only_direct_jump_when_bank_switching_was_disabled()
    {
        // Arrange
        var image = PatchedBoard();
        var original = image.ToArray();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(games[0].MapperNumber, Is.EqualTo(4));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE010));
        Assert.That(games[0].Read(0xE010), Is.EqualTo(0x78));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[0].VerticalMirroring, Is.True);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void hp_should_reject_unpatched_aliases_bad_pointers_and_ambiguous_direct_jumps()
    {
        // Arrange
        var image = PatchedBoard();
        var unchanged = image.ToArray();
        unchanged[End - 32] = 0x8D;
        var duplicate = image.ToArray();
        image.AsSpan(Table + 92, 2).CopyTo(duplicate.AsSpan(Table + 94));
        var ambiguous = image.ToArray();
        image.AsSpan(Table + 43, 3).CopyTo(ambiguous.AsSpan(Table + 20));
        var missing = image.ToArray();
        missing[End - 8192 + 16] = 0;
        var normal = Image(260, 8, 16);

        // Act
        var games = Games(image);
        var rejected = new[] { unchanged, duplicate, ambiguous, missing, normal }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void mapper_45_should_extract_a_complete_group_when_the_second_points_to_an_absent_bank()
    {
        // Arrange
        var image = TableBoard();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(games[0].MapperNumber, Is.EqualTo(4));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE010));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(65536));
    }

    [Test]
    public void mapper_45_should_keep_rejecting_invalid_vectors_inside_present_groups()
    {
        // Arrange
        var image = TableBoard();
        var corrupt = image.ToArray();
        corrupt[Table + 12] = 0;
        var noEntry = image.ToArray();
        noEntry[End - 8192 + 16] = 0;
        var complete = image.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(complete.AsSpan(16 + 65536 - 4), 0xF000);

        // Act
        Action inRange = () => Games(corrupt);
        Action missing = () => Games(noEntry);
        var both = Games(complete);
        var one = Games(image);

        // Assert
        Assert.That(one, Has.Length.EqualTo(1));
        Assert.That(inRange, Throws.TypeOf<InvalidDataException>());
        Assert.That(missing, Throws.TypeOf<InvalidDataException>());
        Assert.That(both.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE010, 0xF000 }));
    }

    [Test]
    public void mapper_45_should_recognize_more_missing_rows_and_repeated_menu_vectors()
    {
        // Arrange
        var image = TableBoard();
        byte[] other = [0, 0, 0, 0x0F, 0xF0, 0, 0, 0, 0, 0, 0, 0x80, 0x20, 0x1C, 0xFC, 0, 0, 0, 0, 0,
            1, 0x68, 0x1E, 0x1A, 0xFE, 0, 0, 0, 0, 0];
        other.CopyTo(image, Table + 20);
        var ambiguous = image.ToArray();
        ambiguous[Table + 35] = 0xE0;
        ambiguous[Table + 36] = 0x20;

        // Act
        var games = Games(image);
        Action invalid = () => Games(ambiguous);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE010 }));
        Assert.That(invalid, Throws.TypeOf<InvalidDataException>());
    }

    private byte[] TableBoard()
    {
        var image = Board(45, 8);
        byte[] read = [0xAD, 5, 1, 0x18, 0x69, 0, 0x85, 2, 0xAD, 6, 1, 0x69, 0xB2, 0x85, 3, 0xA0, 0,
            0xB1, 2, 0x99, 0x4B, 0, 0xB9, 0, 0xB4, 0x99, 0x5B, 0, 0xC8, 0xC0, 10, 0xD0, 0xF0,
            0xB5, 0x4B, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6];
        read.CopyTo(image, Table - 128);
        byte[] rows = [0, 0xC0, 0x30, 0x1D, 0xF0, 0xE0, 0x10, 0, 0, 0, 0, 0, 0x10, 0x1D, 0xF8, 0, 0, 0, 0, 0];
        rows.CopyTo(image, Table);
        image.AsSpan(16 + 65536 - 4, 2).Fill(255);
        return image;
    }

    private byte[] PatchedBoard()
    {
        var image = Board(260, 16);
        byte[] order = [1, 0, 2, 3];
        for (byte index = 0; index < 4; index++)
        {
            byte[] code = [0xA9, 0, 0x8D, 0, 0xA0, 0xA9, (byte)(order[index] * 16), 0x8D, 2, 0x50,
                0xA9, (byte)(index * 8), 0x20, 0xE0, 0xFF, 0xA9, 0x83, 0x8D, 0, 0x50, 0x6C, 0xFC, 0xFF];
            code.CopyTo(image, Table + index * 23);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Table + 92 + index * 2),
                (ushort)(0xB200 + order[index] * 23));
        }
        byte[] jump = [0x4C, 0x10, 0xE0];
        jump.CopyTo(image, Table + 43);
        image[End - 32] = 0x60;
        return image;
    }

    private byte[] Board(int mapper, int pages)
    {
        var image = Image(mapper, 8, pages);
        byte[] start = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20];
        start.CopyTo(image, End - 8192 + 16);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(End - 4), 0xF100);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
