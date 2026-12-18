using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SerialPairTests : BoardFixture
{
    private const int Half = 262144;
    private const int Lower = 16 + Half - 16384;
    private const int Upper = Lower + Half;
    private const int Selection = 16 + 4 * 16384 + 0x1020;

    [Test]
    public void serial_pair_should_restore_both_starts_and_omit_each_transfer_to_the_selector()
    {
        // Arrange
        var image = Pair();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);
        var cards = games.Select(data => NromCartridge.FromINes(data)).ToArray();

        // Assert
        Assert.That(cards, Has.Length.EqualTo(2));
        Assert.That(cards.All(game => game.MapperNumber == 1 && game.BatteryBacked), Is.True);
        Assert.That(cards.All(game => game.ProgramRom.Length == Half && game.CharacterRom.IsEmpty), Is.True);
        Assert.That(cards.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32 }));
        Assert.That(cards.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE000, 0xE000 }));
        Assert.That(cards[0].ProgramRom.Span.Slice(Half - 8192 + 37, 3).ToArray(),
            Is.EqualTo(new byte[] { 0x4C, 0x50, 0xC1 }));
        Assert.That(cards[1].ProgramRom.Span.Slice(Half - 8192 + 26, 3).ToArray(),
            Is.EqualTo(new byte[] { 0x4C, 0x1D, 0xE0 }));
        Assert.That(cards[0].NmiVector, Is.EqualTo(0xE480));
        Assert.That(cards[1].NmiVector, Is.EqualTo(0x0100));
        Assert.That(games.All(game => new CartridgeSplitter().Split(game).Length == 0), Is.True);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void serial_pair_should_require_a_real_outer_switch_and_a_matching_return_in_the_upper_half()
    {
        // Arrange
        var image = Pair();
        var noSwitch = image.ToArray();
        noSwitch[Selection + 14] = 8;
        var wrongPage = image.ToArray();
        wrongPage[Lower + 0x2021] = 2;
        var wrongStore = image.ToArray();
        wrongStore[Selection + 17] = 0xFF;
        var wrongTarget = image.ToArray();
        wrongTarget[Selection + 35]++;
        var noReturn = image.ToArray();
        noReturn[Upper + 0x211E] = 0;
        var nearEnd = image.ToArray();
        nearEnd[Upper + 0x201B] = 255;
        nearEnd[Upper + 0x201C] = 255;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var skipped = new[] { noSwitch, wrongPage, wrongStore, wrongTarget, noReturn, nearEnd }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(skipped.All(children => children.Length == 0), Is.True);
    }

    private byte[] Pair()
    {
        var image = Image(1, 32, 0);
        image[6] |= 2;
        byte[] start = [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x85, 0xFE, 0x85, 0xFF, 0xA9, 6, 0x8D, 1, 0x20,
            0xD8, 0xA2, 2, 0x2C, 2, 0x20, 0x10, 0xFB, 0xCA, 0xD0, 0xF8];
        start.CopyTo(image, Lower + 0x2000);
        start.CopyTo(image, Upper + 0x2000);
        byte[] writer = [0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0, 0x4A,
            0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0, 0x60];
        writer.CopyTo(image, Lower + 0x3000);
        byte[] choose = [0xA9, 4, 0x20, 0, 0xF0, 0x20, 0, 0x90, 0x4C, 0x50, 0xC1];
        choose.CopyTo(image, Lower + 0x2020);
        byte[] transfer = [0xA2, 0x30, 0xBD, 0x2D, 0x90, 0x95, 0x60, 0xCA, 0x10, 0xF8, 0x4C, 0x60, 0,
            0xA9, 0x10, 0x8D, 0, 0xA0, 0x4A, 0x8D, 0, 0xA0, 0x4A, 0x8D, 0, 0xA0, 0x4A, 0x8D, 0, 0xA0,
            0x4A, 0x8D, 0, 0xA0, 0x4C, 0x1D, 0xE0];
        transfer.CopyTo(image, Selection);
        byte[] upper = [0x4C, 0, 0xE1, 0xA9, 0x80, 0x8D, 0, 0x80, 0x8D, 0, 0xC0, 0x8D, 0, 0xE0];
        upper.CopyTo(image, Upper + 0x201A);
        byte[] back = [0xA2, 0x30, 0xBD, 0x0D, 0xE1, 0x95, 0x60, 0xCA, 0x10, 0xF8, 0x4C, 0x60, 0,
            0xA9, 0, 0x8D, 0, 0xA0, 0x8D, 0, 0xA0, 0x8D, 0, 0xA0, 0x8D, 0, 0xA0, 0x8D, 0, 0xA0, 0x6C, 0xFC, 0xFF];
        back.CopyTo(image, Upper + 0x2100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Lower + 16378), 0xE480);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Upper + 16378), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Lower + 16380), 0xE000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Upper + 16380), 0xE000);
        return image;
    }
}
