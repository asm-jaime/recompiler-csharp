using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class MixedBoardSplitTests : BoardFixture
{
    private const int Page = 8192;

    [Test]
    public void mixed_dump_should_reconstruct_the_program_and_character_groups_across_the_declared_boundary()
    {
        // Arrange
        var image = MixedDump();
        var original = image.ToArray();

        // Act
        var images = new CartridgeSplitter().Split(image);
        var games = images.Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0, 3, 2, 2, 3 }));
        Assert.That(games.Select(game => game.ProgramRom.Length / Page), Is.EqualTo(new[] { 2, 2, 4, 16, 16, 4 }));
        Assert.That(games.Select(game => game.CharacterRom.Length / Page), Is.EqualTo(new[] { 1, 1, 4, 0, 0, 4 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC120, 0xC000, 0x8000, 0xC040, 0xFA00, 0x8000 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[200]), Is.EqualTo(new[] { 0, 2, 4, 8, 24, 44 }));
        Assert.That(games.Where(game => !game.CharacterRom.IsEmpty).Select(game => game.CharacterRom.Span[200]),
            Is.EqualTo(new[] { 48, 49, 40, 50 }));
        Assert.That(games[4].ProgramRom.Span[^(Page - 200)], Is.EqualTo(39));
        Assert.That(games[5].CharacterRom.Span[^1], Is.EqualTo(53));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void mixed_dump_should_require_all_six_reset_paths_and_valid_graphics_before_accepting_the_layout()
    {
        // Arrange
        var image = MixedDump();
        var broken = new List<byte[]>();
        foreach (var end in new[] { 2, 4, 8, 24, 40, 48 })
        {
            var invalid = image.ToArray();
            invalid[16 + end * Page - 3] = 0x30;
            broken.Add(invalid);
        }
        var empty = image.ToArray();
        empty.AsSpan(16 + 49 * Page, Page).Fill(255);
        broken.Add(empty);
        var data = image.ToArray();
        data[16 + 44 * Page] = 0;
        broken.Add(data);
        var wrong = image.ToArray();
        wrong[6] |= 2;
        broken.Add(wrong);

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalidGames = broken.Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(invalidGames.All(result => result.Length == 0), Is.True);
    }

    private byte[] MixedDump()
    {
        var image = Image(1, 18, 18);
        for (var index = 0; index < 54; index++)
        {
            var page = image.AsSpan(16 + index * Page, Page);
            page.Fill((byte)index);
            page[180] = 0xAA;
            page[241] = 0x55;
        }
        Program(image, 0, 2, 0xC120);
        Program(image, 2, 2, 0xC000);
        Program(image, 4, 4, 0x8000);
        Program(image, 8, 16, 0xC040);
        Program(image, 24, 16, 0xFA00);
        Program(image, 44, 4, 0x8000);
        return image;
    }

    private void Program(byte[] image, int page, int count, ushort entry)
    {
        var program = image.AsSpan(16 + page * Page, count * Page);
        var offset = entry - 0x10000 + program.Length;
        byte[] reset = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20];
        reset.CopyTo(program[offset..]);
        BinaryPrimitives.WriteUInt16LittleEndian(program[^6..], 0xC080);
        BinaryPrimitives.WriteUInt16LittleEndian(program[^4..], entry);
        BinaryPrimitives.WriteUInt16LittleEndian(program[^2..], 0xF000);
    }
}
