using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3OuterChoiceTests : BoardFixture
{
    private const int Block = 131072;
    private const int End = 16 + 4 * Block;
    private const int Handlers = End - 8192 + 0x400;

    [Test]
    public void mapper_219_should_decode_both_patch_columns_and_the_direct_final_start()
    {
        // Arrange
        var image = FourChoices();
        var original = image.ToArray();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games.All(game => game.MapperNumber == 4 && game.ProgramRom.Length == Block &&
            game.CharacterRom.Length == Block), Is.True);
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE200, 0xE000, 0xE100, 0xE900 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 0, 16, 48 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 18, 16, 17, 19 }));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void mapper_219_should_check_patch_positions_unique_groups_and_the_direct_handler()
    {
        // Arrange
        var image = FourChoices();
        var duplicate = image.ToArray();
        duplicate[Handlers + 22] = 0;
        var cursor = image.ToArray();
        cursor[Handlers - 23] = 2;
        var badPatch = image.ToArray();
        badPatch[Handlers - 5] = 9;
        var missing = image.ToArray();
        missing[Handlers + 42] = 0;
        var recursive = image.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(recursive.AsSpan(Handlers + 68), 0xE300);

        // Act
        var games = Games(image);
        var invalid = new[] { duplicate, cursor, badPatch, missing, recursive }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(invalid.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void mapper_121_should_resolve_pointer_order_and_keep_the_special_board_for_each_half()
    {
        // Arrange
        var image = TwoChoices();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games.All(game => game.MapperNumber == 121 && game.ProgramRom.Length == 2 * Block &&
            game.CharacterRom.Length == 2 * Block), Is.True);
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF700, 0xF400 }));
    }

    [Test]
    public void mapper_121_should_require_the_copied_pair_matching_cursor_and_different_outer_bits()
    {
        // Arrange
        var image = TwoChoices();
        var duplicate = image.ToArray();
        duplicate[Handlers + 21] = 0;
        var cursor = image.ToArray();
        cursor[Handlers + 1] = 0x77;
        var pointers = image.ToArray();
        pointers[Handlers + 75] = 0x10;
        var shortCopy = image.ToArray();
        shortCopy[Handlers + 57] = 3;
        var normal = Image(121, 32, 64);

        // Act
        var games = Games(image);
        var invalid = new[] { duplicate, cursor, pointers, shortCopy, normal }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(invalid.All(children => children.Length == 0), Is.True);
    }

    private byte[] FourChoices()
    {
        var image = Image(219, 32, 64);
        for (var group = 0; group < 4; group++)
        {
            image[End + group * Block] = (byte)(group + 16);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + (group + 1) * Block - 4),
                (ushort)(0xE000 + 256 * group));
        }
        byte[] patch = [0xA0, 0, 0xB9, 0, 0xE4, 0x99, 0, 4, 0xC8, 0xC0, 31, 0xD0, 0xF5,
            0xA5, 5, 0xC9, 3, 0xF0, 44, 0xA5, 5, 0xA8, 0xB9, 18, 0xE4, 0x8D, 1, 4,
            0xB9, 22, 0xE4, 0x8D, 6, 4, 0x4C, 0, 4];
        patch.CopyTo(image, Handlers - patch.Length);
        byte[] select = [0xA9, 0, 0x8D, 2, 0x50, 0xA9, 0, 0x8D, 3, 0x50, 0xA9, 0, 0x8D, 2, 0x80, 0x6C, 0xFC,
            0xFF, 0xC0, 0xC0, 0xC9, 0xC9, 0x20, 0, 0, 0x20,
            0xA0, 0, 0xB9, 42, 0xE4, 0x99, 0, 4, 0xC8, 0xC0, 47, 0xD0, 0xF5, 0x4C, 0, 4,
            0xA9, 0xC9, 0x8D, 2, 0x50, 0xA9, 0x20, 0x8D, 3, 0x50, 0xA9, 0, 0x8D, 2, 0x80,
            0xA0, 0xFF, 0xA2, 0xFF, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8, 0x4C, 0, 0xE9];
        select.CopyTo(image, Handlers);
        return image;
    }

    private byte[] TwoChoices()
    {
        var image = Image(121, 32, 64);
        byte[] code = [0xA5, 0x41, 0xD0, 4, 0xA9, 2, 0x85, 0x41, 0xC6, 0x41];
        code.CopyTo(image, Handlers);
        byte[] arms = [0xA9, 0, 0x8D, 0x80, 0x51, 0xEA, 0xEA, 0x4C, 0, 0xF4,
            0xA9, 0x80, 0x8D, 0x80, 0x51, 0xEA, 0xEA, 0x4C, 0, 0xF7];
        arms.CopyTo(image, Handlers + 10);
        byte[] select = [0xA5, 0x41, 0x0A, 0xAA, 0xBD, 75, 0xE4, 0x85, 4, 0xBD, 76, 0xE4, 0x85, 5, 0xA0, 0,
            0xB1, 4, 0x99, 0, 4, 0xC8, 0xC0, 0xD0, 0xD0, 0xF6, 0xA2, 0, 0x8A, 0x4C, 0, 4];
        select.CopyTo(image, Handlers + 34);
        byte[] pointers = [20, 0xE4, 10, 0xE4];
        pointers.CopyTo(image, Handlers + 75);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
