using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BnromStudyTests : BoardFixture
{
    private const int First = 16;
    private const int Last = 16 + 3 * 32768;
    private const int Handler = Last + 0x5000;

    [Test]
    public void bnrom_should_skip_the_selector_and_keep_the_shared_dictionary_banks_and_interrupt_trampoline()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);
        var cards = games.Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(cards.Length, Is.EqualTo(3));
        Assert.That(cards.All(game => game.MapperNumber == 34 && game.ProgramRom.Length == 131072), Is.True);
        Assert.That(cards.All(game => game.NmiVector == 0x0100), Is.True);
        Assert.That(cards[0].ResetVector, Is.EqualTo(0xFFB0));
        Assert.That(cards[0].ProgramRom.Span.Slice(0x7FB0, 18).ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0x4C, 0x8D, 0, 1, 0xA9, 0x80, 0x8D, 1, 1, 0xA9, 0xBA, 0x8D,
                2, 1, 0x4C, 0x10, 0xAB }));
        Assert.That(cards[1].ProgramRom.Span.Slice(0x7FBF, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x18, 0xAB }));
        Assert.That(cards[2].ResetVector, Is.EqualTo(0xC000));
        Assert.That(games.All(game => new CartridgeSplitter().Split(game).Length == 0), Is.True);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void bnrom_should_validate_copy_source_destinations_repeated_writes_and_all_entry_points()
    {
        // Arrange
        var image = Collection();
        var noJump = image.ToArray();
        noJump[Handler + 62 + 15] = 4;
        var wrongMenu = image.ToArray();
        wrongMenu[First + 0x7FB3] = 0;
        var mismatch = image.ToArray();
        mismatch[Handler + 33] = 1;
        var badEntry = image.ToArray();
        badEntry[Handler + 61] = 0;
        var unchanged = Image(34, 8, 0);

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { noJump, wrongMenu, mismatch, badEntry, unchanged }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(invalid.All(children => children.Length == 0), Is.True);
    }

    private byte[] Collection()
    {
        var image = Image(34, 8, 0);
        byte[] reset = [0xA9, 3, 0x8D, 0xF3, 0xFF, 0x4C, 0, 0xE0,
            0xA2, 0, 0xBD, 0xB0, 0xFF, 0x9D, 0, 6, 0xE8, 0xE0, 8, 0xD0, 0xF5, 0x4C, 0, 6];
        for (var offset = First; offset < image.Length; offset += 32768)
        {
            reset.CopyTo(image, offset + 0x7FB0);
            image[offset + 0x7FF3] = 3;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 32762), 0x0100);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 32764), 0xFFB8);
        }
        byte[] arm = [0xA9, 0, 0x8D, 0xF0, 0xFF, 0xA9, 0x4C, 0x8D, 0, 1,
            0xA9, 0x80, 0x8D, 1, 1, 0xA9, 0xBA, 0x8D, 2, 1, 0x4C, 0x10, 0xAB];
        byte[] select = [0xA5, 0x11, 0xD0, 23, .. arm, 0xC9, 1, 0xD0, 23, .. arm,
            0xA9, 0, 0x8D, 0xF0, 0xFF, 0x4C, 0, 0xC0,
            0xA2, 0, 0xBD, 0, 0xD0, 0x9D, 0, 6, 0xE8, 0xE0, 64, 0xD0, 0xF5, 0x4C, 0, 6];
        select[52] = 0x18;
        select.CopyTo(image, Handler);
        return image;
    }
}
