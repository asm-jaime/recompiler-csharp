using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FkGraphicsMenuTests : BoardFixture
{
    private const int Menu = 16 + 63 * 8192;

    [Test]
    public void fk_graphics_menu_should_honor_the_directory_order_and_graphics_copy_length()
    {
        // Arrange
        var image = Collection();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 3, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 80, 72, 66 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 96, 106, 104 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 65536, 16384, 8192 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE130, 0xE120, 0xE110 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
    }

    [Test]
    public void fk_graphics_menu_should_require_consistent_rows_and_a_bounded_directory()
    {
        // Arrange
        var image = Collection();
        var wrongEnd = image.ToArray();
        wrongEnd[Menu] = 69;
        var wrongPage = image.ToArray();
        wrongPage[Menu + 12] = 0xFC;
        var unrelated = image.ToArray();
        unrelated[Menu + 0x135] = 0;

        // Act
        var games = Games(image);
        var invalid = new[] { wrongEnd, wrongPage, unrelated }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(invalid.All(remaining => remaining.Length == 0), Is.True);
    }

    [Test]
    public void fk_graphics_menu_should_decode_the_smallest_and_largest_transfer_sizes()
    {
        // Arrange
        var image = Collection();
        image[Menu + 4] = 0x46;
        image[Menu + 12] = 0x54;
        image[Menu + 20] = 1;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 131072, 32768, 8192 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 96, 106, 104 }));
    }

    private byte[] Collection()
    {
        var image = Image(176, 64, 0, 2);
        byte[] rows =
        [
            67, 5, 0, 0x30, 0x46, 66, 0, 0,
            75, 4, 0, 0x30, 0x55, 72, 0x80, 0,
            95, 2, 0, 0x30, 2, 80, 0, 0
        ];
        rows.CopyTo(image, Menu);
        new byte[] { 2, 1, 0 }.CopyTo(image, Menu + 0x800);
        byte[] lookup = [0xA5, 0x60, 0x18, 0x65, 0xB5, 0xAA, 0xBD, 0, 0xE8, 0x85, 0xE4,
            0xA9, 0, 0x85, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26, 0xE5, 6, 0xE4, 0x26, 0xE5,
            0xA9, 0, 0x18, 0x65, 0xE4, 0x85, 6, 0xA9, 0xE0, 0x65, 0xE5, 0x85, 7, 0xA0, 0, 0xB1, 6, 0x85, 0x80];
        lookup.CopyTo(image, Menu + 0x100);
        byte[] transfer = [0xA5, 0x69, 0x8D, 0xF0, 0x50, 0xA9, 6, 0x8D, 0, 0x80, 0xA9, 0, 0x8D, 1, 0x80,
            0xA5, 0x6B, 0x4A, 0x8D, 0xF1, 0x50, 0xA5, 0x6D, 0x8D, 0xF2, 0x50, 0xA5, 0x86, 0x29, 0x80, 0x0A, 0x2A, 0x8D, 0, 0xA0];
        transfer.CopyTo(image, Menu + 0x132);
        byte[] count = [0xA5, 0xB0, 0xAA, 0xBD, 0xD0, 0xFB, 0x85, 0xB5, 0xAD, 0xF2, 0xFF, 0x38, 0xE5, 0xB5, 0x85, 0xB6];
        count.CopyTo(image, Menu + 0x180);
        image[Menu + 0x1FF2] = 3;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 68 * 8192 - 4), 0xE110);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 76 * 8192 - 4), 0xE120);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 96 * 8192 - 4), 0xE130);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
