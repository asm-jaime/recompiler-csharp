using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class HpSelectionTests : BoardFixture
{
    private byte[] Collection()
    {
        var image = Image(260, 32, 64);
        var program = image.AsSpan(16);
        BinaryPrimitives.WriteUInt16LittleEndian(program[(131072 - 4)..], 0xC040);
        BinaryPrimitives.WriteUInt16LittleEndian(program[(262144 - 4)..], 0xFFB0);
        BinaryPrimitives.WriteUInt16LittleEndian(program[(524288 - 4)..], 0xFA92);
        image[16 + 524288 + 262144] = 101;
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private byte[] Dispatch(ushort address)
    {
        var low = (byte)address;
        var high = (byte)(address >> 8);
        return [0xA9, 0, 0x8D, 0, 0xA0, 0xA9, 32, 0x8D, 2, 0x50, 0xA9, 16, 0x8D, 1, 0x50,
            0xA9, 0x80, 0x8D, 0, 0x50, 0x6C, 0xFC, 0xFF,
            0xA9, 1, 0x8D, 0, 0xA0, 0xA9, 0, 0x8D, 2, 0x50, 0xA9, 0, 0x8D, 1, 0x50,
            0xA9, 0x82, 0x8D, 0, 0x50, 0x4C, 0x80, 0xC0, (byte)(low + 23), high, low, high];
    }

    [Test]
    public void hp_selection_should_follow_pointer_order_and_lock_after_prg_and_chr_writes()
    {
        // Arrange
        var image = Collection();
        Dispatch(0xF310).CopyTo(image, 16 + 0x3F310);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 4, 4 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC080, 0xFA92 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 262144 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 101 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void hp_selection_should_read_handlers_copied_from_character_rom_to_internal_ram()
    {
        // Arrange
        var image = Collection();
        Dispatch(0x0610).CopyTo(image, 16 + 524288 + 0x6310);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC080, 0xFA92 }));
    }

    [Test]
    public void hp_selection_should_resolve_two_paths_into_the_shared_register_writer()
    {
        // Arrange
        var image = Collection();
        byte[] code = [0xA2, 32, 0xA0, 16, 0xD0, 4, 0xA2, 0, 0xA0, 0, 0xA9, 0, 0x8D, 0, 0xA0,
            0x8E, 2, 0x50, 0x8C, 1, 0x50, 0xA9, 0x80, 0x8D, 0, 0x50, 0xE0, 0, 0xD0, 3,
            0x4C, 0x51, 0xE0, 0x6C, 0xFC, 0xFF, 0xC0, 0xBF, 0xC6, 0xBF];
        code.CopyTo(image, 16 + 0x2BFC0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFA92, 0xE051 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 32, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 101, 0 }));
    }

    [Test]
    public void hp_selection_should_leave_an_incomplete_dispatch_table_unclaimed()
    {
        // Arrange
        var image = Collection();
        var code = Dispatch(0xF300);
        code[^2] = 3;
        code.CopyTo(image, 16 + 0x3F300);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }
}
