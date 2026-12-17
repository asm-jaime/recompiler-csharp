using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FixedGroupTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void color_dreams_should_keep_the_inner_switches_in_each_selected_pair_of_groups()
    {
        // Arrange
        var image = Image(46, 12, 24);
        byte[] code = [0xA2, 0, 0xBD, 0, 0x83, 0x9D, 0, 3, 0xE8, 0xD0, 0xF7, 0x4C, 0, 3];
        byte[] select = [0xA6, 0x10, 0xBD, 0x14, 3, 0x8D, 0x66, 0x66, 0xEA, 0xEA, 0xA9, 0, 0x8D,
            0x88, 0x88, 0xEA, 0xEA, 0x6C, 0xFC, 0xFF, 0x12, 0x21];
        code.CopyTo(image, 16 + 0x205);
        select.CopyTo(image, 16 + 0x300);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 98304 - 4), 0xC800);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 163840 - 4), 0xE000);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE000, 0xC800 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 64, 128 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 8 }));
        Assert.That(games.All(game => game.MapperNumber == 46 && game.ProgramRom.Length == 65536 &&
            game.CharacterRom.Length == 65536), Is.True);
    }

    private byte[] BmcMenu()
    {
        var image = Image(51, 32, 0);
        byte[] copy = [0xA0, 0, 0xB9, 0, 0x8C, 0x99, 0, 3, 0xC8, 0xD0, 0xF7, 0x4C, 0, 3];
        byte[] code = [0xA5, 6, 0x0A, 0xAA, 0xBD, 0x43, 3, 0x8D, 0, 0x80, 0xBD, 0x44, 3, 0xF0, 3,
            0x20, 0x23, 3, 0xA6, 6, 0xBD, 0x49, 3, 0x8D, 0, 0x60, 0xBD, 0x47, 3, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        copy.CopyTo(image, 16 + 0x848);
        code.CopyTo(image, 16 + 0xC00);
        new byte[] { 5, 0xA0, 0, 0, 6, 12, 18, 0 }.CopyTo(image, 16 + 0xC43);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 7 * 32768 - 4), 0xC020);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 16 * 32768 - 4), 0xC001);
        return image;
    }

    [Test]
    public void bmc51_should_include_the_second_program_switched_by_a_low_window_helper()
    {
        // Arrange
        var image = BmcMenu();
        image[16 + 0xC49] = 2;
        image[16 + 0xC47] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 65536 - 4), 0x8010);
        var helper = 16 + 39 * 8192 + 0x1F00;
        new byte[] { 0xA9, 9, 0x8D, 0, 0x80, 0xAD, 0, 0x80, 0xA9, 1, 0x8D, 0, 0x80, 0x60 }
            .CopyTo(image, helper);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(51));
        Assert.That(game.ProgramRom.Span[9 * 32768], Is.EqualTo(36));
        Assert.That(game.ProgramRom.Span[32768], Is.EqualTo(4));
        Assert.That(game.ResetVector, Is.EqualTo(0x8000));
    }

    [Test]
    public void bmc51_should_keep_the_low_program_window_when_the_address_lines_select_another_bank()
    {
        // Arrange
        var image = BmcMenu();
        image[16 + 0xC49] = 2;

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(51));
        Assert.That(game.ProgramRom.Span[0], Is.EqualTo(24));
        Assert.That(game.ProgramRom.Span[^8192], Is.EqualTo(59));
        Assert.That(game.ResetVector, Is.EqualTo(0xC020));
    }

    [Test]
    public void bmc51_should_follow_the_graphics_and_mode_tables_for_each_slot()
    {
        // Arrange
        var image = BmcMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xC020));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(21));
        Assert.That(games[0].VerticalMirroring, Is.False);
        Assert.That(games[1].MapperNumber, Is.EqualTo(51));
        Assert.That(games[1].ProgramRom.Span[^131072], Is.EqualTo(48));
        Assert.That(games[1].ResetVector, Is.EqualTo(0x8000));
    }
}
