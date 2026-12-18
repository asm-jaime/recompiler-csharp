using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OuterHalfSplitTests : BoardFixture
{
    private const int Page = 16384;
    private const int Menu = 16 + 19 * Page;
    private const int Dispatch = Menu + 0x300;

    [Test]
    public void partial_outer_groups_should_follow_the_menu_order_and_pair_the_two_halves()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);
        var cards = games.Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(cards, Has.Length.EqualTo(6));
        Assert.That(cards.Select(game => game.MapperNumber), Is.All.EqualTo(4));
        Assert.That(cards.Select(game => game.ProgramRom.Length),
            Is.EqualTo(new[] { 32768, 131072, 131072, 32768, 32768, 32768 }));
        Assert.That(cards.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 38, 0, 16, 32, 34, 36 }));
        Assert.That(cards.Select(game => game.ProgramRom.Span[Page]), Is.EqualTo(new[] { 54, 2, 18, 48, 50, 52 }));
        Assert.That(cards.Select(game => game.CharacterRom.Length),
            Is.EqualTo(new[] { 8192, 131072, 0, 32768, 32768, 32768 }));
        Assert.That(cards[0].CharacterRom.Span[0], Is.EqualTo(224));
        Assert.That(cards[1].CharacterRom.Span[0], Is.Zero);
        Assert.That(cards[4].CharacterRom.Span[0], Is.EqualTo(160));
        Assert.That(cards[0].VerticalMirroring, Is.True);
        Assert.That(cards[4].VerticalMirroring, Is.False);
        Assert.That(cards[4].ResetVector, Is.EqualTo(0x7000));
        Assert.That(cards[4].Trainer.Span[..12].ToArray(),
            Is.EqualTo(new byte[] { 0xA2, 0, 0xBD, 14, 0x70, 0x9D, 0, 1, 0xE8, 0xD0, 0xF7, 0x4C }));
        Assert.That(cards[4].Trainer.Span.Slice(14, 256).ToArray(), Is.EqualTo(image[(Menu + 0x700)..(Menu + 0x800)]));
        Assert.That(games.All(game => new CartridgeSplitter().Split(game).Length == 0), Is.True);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void partial_outer_groups_should_require_the_ram_launcher_bank_writes_and_a_unique_order()
    {
        // Arrange
        var image = Collection();
        var invalid = new List<byte[]>();
        foreach (var offset in new[] { Menu + 0x102, Menu + 0x10C, Dispatch + 4, Dispatch + 0x19,
            Dispatch + 0x38, Dispatch + 0xC1 })
        {
            var candidate = image.ToArray();
            candidate[offset]++;
            invalid.Add(candidate);
        }
        var repeated = image.ToArray();
        repeated[Menu + 0x200] = repeated[Menu + 0x201];
        invalid.Add(repeated);
        var single = Image(4, 32, 64);

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = invalid.Append(single).Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(6));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void partial_outer_groups_should_skip_a_pair_without_valid_vectors()
    {
        // Arrange
        var image = Collection();
        image[16 + 27 * Page - 3] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(5));
        Assert.That(games.Select(game => NromCartridge.FromINes(game).ProgramRom.Span[0]),
            Is.EqualTo(new[] { 38, 0, 16, 32, 34 }));
    }

    private byte[] Collection()
    {
        var image = Image(4, 32, 64);
        byte[] copy = [0xA2, 0, 0xBD, 0, 0x83, 0x9D, 0, 2, 0xE8, 0xD0, 0xF7, 0xA9, 0, 0x8D, 0, 0x20,
            0x8D, 1, 0x20, 0xA4, 0x15, 0xBE, 0, 0x82, 0x4C, 0, 2];
        copy.CopyTo(image, Menu + 0x100);
        new byte[] { 7, 1, 8, 2, 0, 3, 9, 4, 5, 6 }.CopyTo(image, Menu + 0x200);
        byte[] dispatch = [0xD0, 6, 0x8D, 0x80, 0x80, 0x4C, 0, 0xF8,
            0xCA, 0xD0, 6, 0x8D, 0x80, 0xA0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 11, 0xA2, 0, 0x20, 0xA2, 2, 0x8D, 0x80, 0xC0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 11, 0xA2, 128, 0x20, 0xA2, 2, 0x8D, 0x80, 0xC0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 16, 0xA9, 0, 0x8D, 0, 0xA0, 0xA2, 0xE0, 0x20, 0xC1, 2, 0x8D, 0x80, 0xE0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 27, 0xA9, 1, 0x8D, 0, 0xA0, 0xA2, 0, 0xBD, 0, 0x87, 0x9D, 0, 1, 0xE8, 0xD0, 0xF7,
            0xA2, 0xE2, 0x20, 0xC1, 2, 0x8D, 0x80, 0xE0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 16, 0xA9, 0, 0x8D, 0, 0xA0, 0xA2, 0xE4, 0x20, 0xC1, 2, 0x8D, 0x80, 0xE0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 21, 0xA9, 0, 0x8D, 0, 0xA0, 0xA2, 96, 0x20, 0xA2, 2,
            0xA2, 0xE6, 0x20, 0xC1, 2, 0x8D, 0x80, 0xE0, 0x6C, 0xFC, 0xFF,
            0xCA, 0xD0, 13, 0xA9, 0, 0x8D, 0, 0xA0, 0xA2, 112, 0x20, 0xA2, 2, 0x6C, 0xFC, 0xFF,
            0xA2, 248, 0x20, 0xA2, 2, 0x6C, 0xFC, 0xFF, 0x60,
            0xA0, 0, 0x8C, 0, 0x80, 0x8E, 1, 0x80, 0xC8, 0x8C, 0, 0x80, 0xE8, 0xE8, 0xE8, 0x8E, 1, 0x80,
            0xC8, 0x8C, 0, 0x80, 0xE8, 0x8E, 1, 0x80, 0xC0, 5, 0x90, 0xF4, 0x60,
            0xA0, 6, 0x8C, 0, 0x80, 0x8E, 1, 0x80, 0xC8, 0x8C, 0, 0x80, 0xE8, 0x8E, 1, 0x80, 0x60];
        dispatch.CopyTo(image, Dispatch);
        image[Menu + 0x700] = 0x60;
        foreach (var page in new[] { 7, 15, 24, 25, 26, 27 })
        {
            var offset = 16 + page * Page;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + Page - 6), 0xC150);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + Page - 4), 0xC100);
            new byte[] { 0x78, 0xA2, 0xFF, 0x9A }.CopyTo(image, offset + 0x100);
        }
        return image;
    }
}
