using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CopiedApplicationTests : BoardFixture
{
    private const int Page = 32768;
    private const int Menu = 16;

    [Test]
    public void study_launchers_should_resolve_copied_direct_and_indirect_bank_selections()
    {
        // Arrange
        var image = Collection(241);
        var original = image.ToArray();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8100, 0xC200, 0xE400 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 4, 12 }));
        Assert.That(games.All(game => game.ProgramRom.Length == Page && game.CharacterRom.IsEmpty), Is.True);
        Assert.That(games.All(game => game.MapperNumber == 0), Is.True);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void study_launchers_should_use_the_board_for_doubled_selectors_and_shared_byte_tables()
    {
        // Arrange
        var image = Collection(15);
        var altered = image.ToArray();
        altered[Menu + 0x401] = 6;

        // Act
        var games = Games(image);
        var invalid = Games(altered);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8100, 0xC200, 0xE400 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 4, 12 }));
        Assert.That(invalid.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8100, 0xE400 }));
    }

    [Test]
    public void study_launchers_should_ignore_unreferenced_code_short_copies_and_repeated_games()
    {
        // Arrange
        var image = Collection(241);
        var invalid = image.ToArray();
        invalid[Menu + 0x160 + 10] = 5;
        invalid[Menu + 0x1B0 + 7] = 0x40;
        var repeat = image.ToArray();
        image.AsSpan(Menu + 0x220, 11).CopyTo(repeat.AsSpan(Menu + 0x340));
        var vector = image.ToArray();
        vector.AsSpan(Menu + Page * 4 - 4, 2).Fill(255);

        // Act
        var games = Games(image);
        var skipped = Games(invalid);
        var distinct = Games(repeat);
        var reduced = Games(vector);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(skipped, Is.Empty);
        Assert.That(distinct.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8100, 0xC200 }));
        Assert.That(reduced.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8100, 0xC200 }));
    }

    private byte[] Collection(int mapper)
    {
        var image = Image(mapper, 8, 0);
        var step = mapper switch
        {
            15 => 2,
            _ => 1
        };
        byte[] first = [0xA0, 0, 0xB9, 0x20, 0x82, 0x99, 0, 6, 0xC8, 0xD0, 0xF7, 0x4C, 0, 6];
        first.CopyTo(image, Menu + 0x120);
        byte[] second = [0xA2, 0, 0xBD, 0x80, 0x82, 0x9D, 0, 0x76, 0xE8, 0xE0, 48, 0xD0, 0xF5, 0x60];
        second.CopyTo(image, Menu + 0x160);
        byte[] prepare = [0x20, 0x60, 0x81, 0x4C, 0, 0x76];
        prepare.CopyTo(image, Menu + 0x180);
        byte[] third = [0xA0, 0, 0xB9, 0x40, 0x83, 0x99, 0, 7, 0xC8, 0xC0, 48, 0xD0, 0xF5, 0x4C, 0, 7];
        third.CopyTo(image, Menu + 0x1B0);
        byte[] direct = [0xA9, (byte)(2 * step), 0xAC, 0, 0x80, 0x99, 0, 0x80, 0x4C, 0, 0x81];
        direct.CopyTo(image, Menu + 0x220);
        byte[] table = [0x20, 0x90, 0x80, 0xA0, 1, 0xB9, 0, 0x84, 0x99, 0, 0x84,
            0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x4C, 0, 0xC2];
        if (mapper == 15)
        {
            direct[5] = 0x8D;
            direct.CopyTo(image, Menu + 0x220);
            table[8] = 0x8D;
            table[10] = 0x80;
        }
        table.CopyTo(image, Menu + 0x280);
        byte[] indirect = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA9, (byte)(3 * step), 0x8D, 0,
            0x80, 0x6C, 0xFC, 0xFF];
        indirect.CopyTo(image, Menu + 0x340);
        byte[] unused = [0xA9, (byte)step, 0x8D, 0, 0x80, 0x4C, 0, 0xC4];
        unused.CopyTo(image, Menu + 0x380);
        for (var index = 0; index < 4; index++)
        {
            image[Menu + 0x400 + index] = (byte)(index * step);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Menu + Page * 4 - 4), 0xE400);
        byte[] start = [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20];
        start.CopyTo(image, Menu + 2 * Page + 0x100);
        start.CopyTo(image, Menu + Page + 0x4200);
        start.CopyTo(image, Menu + 3 * Page + 0x6400);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
}
