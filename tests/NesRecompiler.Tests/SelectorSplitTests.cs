using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SelectorSplitTests : BoardFixture
{
    [Test]
    public void kaiser_7022_should_follow_the_indexed_program_table_and_mirroring_bits()
    {
        // Arrange
        var image = Image(175, 4, 4);
        byte[] select = [0xA6, 6, 0xBD, 0x10, 0xC4, 0x8D, 0, 0xA0, 0x4A, 0x4A, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        select.CopyTo(image, 16 + 0x241);
        new byte[] { 0x12, 3, 0x11 }.CopyTo(image, 16 + 0x410);
        for (var index = 1; index <= 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + index * 16384 - 4), (ushort)(0xC000 + index));
        }

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC003, 0xC004, 0xC002 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 16, 24, 8 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true, false }));
        Assert.That(games.All(game => game.MapperNumber == 0), Is.True);
    }

    [Test]
    public void kaiser_7022_should_reject_a_selector_that_would_enter_the_menu_again()
    {
        // Arrange
        var image = Image(175, 4, 4);
        byte[] select = [0xA6, 6, 0xBD, 0x10, 0xC4, 0x8D, 0, 0xA0, 0x4A, 0x4A, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        select.CopyTo(image, 16 + 0x241);
        new byte[] { 0x12, 0, 0x11 }.CopyTo(image, 16 + 0x410);
        for (var index = 1; index <= 4; index++)
        {
            image[16 + index * 16384 - 3] = 0xC0;
        }

        // Act
        Action split = () => new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void caltron_should_use_parallel_selectors_and_preserve_switchable_character_groups()
    {
        // Arrange
        var image = Image(41, 16, 16);
        byte[] start = [0xA4, 9, 0xBE, 0x50, 0xF5, 0xB9, 0x53, 0xF5, 0xA8, 0x8D, 4, 0x60, 0x8D, 4, 0x60,
            0x99, 0xF0, 0xFF, 0x99, 0xF0, 0xFF, 0x9D, 0, 0x60, 0x9D, 0, 0x60, 0x6C, 0xFC, 0xFF];
        start.CopyTo(image, 16 + 0x7198);
        new byte[] { 0x1D, 0x2B, 1, 0, 2, 3 }.CopyTo(image, 16 + 0x7550);
        for (var index = 1; index <= 8; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + index * 32768 - 4), (ushort)(0x9000 + index));
        }

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9006, 0x9004, 0x9002 }));
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 3, 0, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 32768, 8192, 8192 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 96, 48, 24 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
        var console = DendyConsole.PowerOn(games[0]);
        console.Write(0x8000, 3);
        Assert.That(Video(console, 0), Is.EqualTo(120));
    }

    [Test]
    public void mapper_200_should_extract_a_shared_menu_bank_at_the_table_entry_and_drop_repeats()
    {
        // Arrange
        var image = Image(200, 4, 4);
        byte[] build = [0xA9, 0x8D, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4, 0xC8, 0xE8,
            0xE8, 0xE8, 0xEA, 0xEA, 0xA9, 0x4C, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4];
        build.CopyTo(image, 16 + 843);
        byte[] table = [0, 0, 0, 0, 0xF0, 0x82, 0xC0, 0x41, 1, 0, 0, 0, 0xF0, 0x80, 0xC0, 0x33,
            2, 0, 0, 0, 0xF0, 0x81, 0xC0, 0x15, 3, 0, 0, 0, 0xF0, 0x83, 0xC0, 0x87];
        table.CopyTo(image, 16 + 1364);
        table.CopyTo(image, 16 + 1364 + table.Length);
        image[16 + 16384 - 3] = 0xE0;
        for (var index = 0; index < 4; index++)
        {
            image.AsSpan(16 + index * 16384, 256).Fill(0x78);
        }

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC041, 0xC033, 0xC015, 0xC087 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 16, 0, 8, 24 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 16384), Is.True);
    }
}
