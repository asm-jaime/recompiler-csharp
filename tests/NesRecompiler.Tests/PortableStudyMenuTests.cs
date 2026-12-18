using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class PortableStudyMenuTests : BoardFixture
{
    private const int Table = 16 + 0x1300;

    [Test]
    public void portable_menu_should_keep_cursor_order_and_preloaded_graphics_from_a_shared_page()
    {
        // Arrange
        var image = Collection(16, 0xA2, 1, 3);
        image[16 + 15 * 32768 + 8192] = 0x51;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 4, 12 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC002, 0xC001, 0xC003 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 8192, 0, 0 }));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(0x51));
    }

    [Test]
    public void portable_menu_should_support_a_local_entry_and_a_banked_upper_half()
    {
        // Arrange
        var image = Collection(1, 4, 0, 2);
        for (var bank = 4; bank < 8; bank++)
        {
            var start = 16 + bank * 32768;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(start + 32764), 0xE100);
            new byte[] { 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xEA, 0xA9, 4, 0x8D, 0, 0x80, 0x4C, 0, 0xC0 }
                .CopyTo(image, start + 0x6100);
        }
        Array.Resize(ref image, 16 + 8 * 32768);
        image[4] = 16;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100, 0xF900, 0xC002 }));
        Assert.That(games[0].MapperNumber, Is.EqualTo(241));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[0].ProgramRom.Span[32768], Is.EqualTo(20));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(32768));
    }

    [Test]
    public void portable_menu_should_preserve_a_bank_list_used_by_a_ram_startup_service()
    {
        // Arrange
        var image = Collection(7, 3, 1);
        var start = 16 + 3 * 32768;
        byte[] loader = [0xA2, 0, 0xBD, 0x80, 0xBE, 0x9D, 0xC0, 6, 0xE8, 0xE0, 16, 0x90, 0xF5, 0x4C, 0xC0, 6];
        loader.CopyTo(image, start + 0x4003);
        new byte[] { 0xAD, 0xF3, 0xFF, 0x8D, 0, 0x80, 0x4C, 0, 0xE0 }.CopyTo(image, start + 0x3E80);
        new byte[] { 5, 3, 5, 4 }.CopyTo(image, start + 0x7FF0);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(241));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(3 * 32768));
        Assert.That(game.ProgramRom.Span[32768], Is.EqualTo(16));
        Assert.That(game.ProgramRom.Span[65536], Is.EqualTo(20));
    }

    [Test]
    public void portable_menu_should_require_the_ram_switch_and_cursor_bound()
    {
        // Arrange
        var noSwitch = Collection(7, 1, 2);
        var noBound = Collection(7, 1, 2);
        noSwitch[Table + 0x82] = 0;
        noBound[Table - 128] = 0;

        // Act
        var switches = Games(noSwitch);
        var cursors = Games(noBound);

        // Assert
        Assert.That(switches, Is.Empty);
        Assert.That(cursors, Is.Empty);
    }

    private byte[] Collection(byte special, params byte[] banks)
    {
        var image = Image(241, 32, 0);
        new byte[] { 0xE6, 0x10, 0xA5, 0x10, 0xC9, (byte)banks.Length, 0xD0, 4, 0xA9, 0, 0x85, 0x10 }
            .CopyTo(image, Table - 128);
        byte[] choose = [0xA6, 0x10, 0xE0, special, 0xD0, 11, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 0xFF, 1, 0x4C, 0, 0xF9,
            0xBD, 0, 0x93, 0x85, 0x10, 0x30, 3, 0x4C, 0x20, 0x93, 0x4C, 0x40, 0x93];
        choose.CopyTo(image, Table - 64);
        banks.CopyTo(image, Table);
        new byte[] { 0xA2, 15, 0xBD, 0x80, 0x93, 0x9D, 0, 7, 0xCA, 0x10, 0xF7, 0x4C, 0, 7 }
            .CopyTo(image, Table + 0x20);
        new byte[] { 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA2, 0x70, 0xBD, 0xA0, 0x93,
            0x9D, 0, 7, 0xCA, 0x10, 0xF7, 0x4C, 0, 7 }.CopyTo(image, Table + 0x40);
        new byte[] { 0xA5, 0x10, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF }.CopyTo(image, Table + 0x80);
        new byte[] { 0xA9, 15, 0x8D, 0, 0x80, 0xA5, 0x10, 0x29, 0xF0, 0x85, 1, 0xA9, 0, 0x85, 0,
            0xA2, 32, 0xA0, 0, 0xB1, 0, 0x8D, 7, 0x20 }.CopyTo(image, Table + 0xA0);
        for (var bank = 0; bank < 16; bank++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + bank * 32768 + 32764), (ushort)(0xC000 + bank));
        }
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
