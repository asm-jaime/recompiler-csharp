using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class AutomaticSplitTests : BoardFixture
{
    private byte[] Collection(int mapper = 104)
    {
        var image = Image(mapper, 48, 0);
        image[6] |= 1;
        for (var group = 0; group < 3; group++)
        {
            var offset = 16 + group * 262144;
            image[offset + 7] = (byte)group;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 262144 - 4), (ushort)(0xC200 + group));
        }
        return image;
    }

    private void Menu(byte[] image, int bank, byte[] order)
    {
        var start = 16 + 16384 * bank;
        byte[] code = [0xA9, 0xD0, 0x85, 0x41, 0xA9, 0x82, 0x85, 0x42, 0xAC, 0x50, 0x02,
            0xB1, 0x41, 0x8D, 0xAA, 0x91, 0xC9, 0x08, 0xF0, 0x03, 0x6C, 0xFC, 0xFF, 0x4C, 0x23, 0xD1];
        code.CopyTo(image, start + 33);
        order.CopyTo(image, start + 0x2D0);
    }

    [Test]
    public void camerica_should_find_banked_selection_and_direct_branch_in_menu_order()
    {
        // Arrange
        var image = Collection();
        Menu(image, 5, [10, 8, 9]);
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(image, Is.EqualTo(original));
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games.Select(game => game[23]), Is.EqualTo(new[] { 2, 0, 1 }));
        var cards = games.Select(game => NromCartridge.FromINes(game)).ToArray();
        Assert.That(cards.Select(card => card.MapperNumber), Is.All.EqualTo(71));
        Assert.That(cards.Select(card => card.VerticalMirroring), Is.All.True);
        Assert.That(cards.Select(card => card.ResetVector), Is.EqualTo(new[] { 0xC202, 0xD123, 0xC201 }));
    }

    [Test]
    public void camerica_should_handle_legacy_header_trailer_and_absolute_indexed_dispatch()
    {
        // Arrange
        var image = Collection(71);
        byte[] code = [0xBD, 0xF0, 0xC0, 0x8D, 0x90, 0x8F, 0x6C, 0xFC, 0xFF];
        var fixedBank = 16 + 15 * 16384;
        code.CopyTo(image, fixedBank);
        new byte[] { 9, 10, 8 }.CopyTo(image, fixedBank + 0xF0);

        // Act
        var games = new CartridgeSplitter().Split([.. image, .. new byte[32]]);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games.Select(game => game[23]), Is.EqualTo(new[] { 1, 2, 0 }));
        Assert.That(games[0], Has.Length.EqualTo(16 + 262144));
    }

    [Test]
    public void camerica_should_use_corrected_headerless_layout_before_splitting()
    {
        // Arrange
        var image = Collection();
        Menu(image, 7, [9, 8, 10]);
        var layout = new CartridgeLayout(0, 3 * 262144, 0, 104, 0, 0, 8192, 1);

        // Act
        var games = new CartridgeSplitter().Split(image[16..], layout);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[0][23], Is.EqualTo(1));
        Assert.That(games[1][^3], Is.EqualTo(0xD1));
    }

    [Test]
    public void camerica_should_report_unsafe_collections_instead_of_guessing_slots()
    {
        // Arrange
        var duplicate = Collection();
        Menu(duplicate, 5, [8, 8, 9]);
        var ambiguous = Collection();
        Menu(ambiguous, 1, [9, 10, 8]);
        Menu(ambiguous, 4, [10, 8, 9]);
        var splitter = new CartridgeSplitter();

        // Act
        Action absent = () => splitter.Split(Collection());
        Action repeated = () => splitter.Split(duplicate);
        Action conflict = () => splitter.Split(ambiguous);
        Action shortImage = () => splitter.Split(ambiguous[..^1]);

        // Assert
        Assert.That(absent, Throws.TypeOf<InvalidDataException>());
        Assert.That(repeated, Throws.TypeOf<InvalidDataException>());
        Assert.That(conflict, Throws.TypeOf<InvalidDataException>());
        Assert.That(shortImage, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void single_game_should_bypass_split_even_when_menu_like_bytes_are_present()
    {
        // Arrange
        var image = Image(71, 16, 0);
        Menu(image, 5, [10, 8, 9]);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }
}
