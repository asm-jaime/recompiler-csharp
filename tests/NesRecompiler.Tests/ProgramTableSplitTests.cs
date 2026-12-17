using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ProgramTableSplitTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private void Reset(byte[] image, int group, ushort entry) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + (group + 1) * 32768 - 4), entry);

    [Test]
    public void mapper_241_should_follow_indexed_bank_handlers_in_selector_order()
    {
        // Arrange
        var image = Image(241, 8, 0);
        Reset(image, 0, 0x8000);
        Reset(image, 1, 0x8456);
        Reset(image, 2, 0x9001);
        Reset(image, 3, 0xE123);
        byte[] directory = [0x0A, 0xAA, 0xBD, 0, 0x81, 0x85, 0, 0xE8, 0xBD, 0, 0x81, 0x85, 1,
            0x6C, 0, 0, 13, 0x81, 6, 0x81, 20, 0x81];
        byte[] actions = [0xA9, 1, 0x85, 0x4E, 0x4C, 0x1B, 0x81, 0xA9, 3, 0x85, 0x4E, 0x4C, 0x1B, 0x81,
            0xA9, 2, 0x85, 0x4E, 0x4C, 0x1B, 0x81];
        byte[] transfer = [0xA0, 0, 0xB9, 0x2B, 0x81, 0x99, 0, 6, 0xC8, 0xC0, 32, 0x90, 0xF5, 0x4C, 0, 6,
            0xA5, 0x4E, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        directory.CopyTo(image, 16 + 0xF0);
        actions.CopyTo(image, 16 + 0x106);
        transfer.CopyTo(image, 16 + 0x11B);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0, 0 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE123, 0x8456, 0x9001 }));
    }

    [Test]
    public void mapper_241_should_keep_one_program_with_a_table_of_levels_intact()
    {
        // Arrange
        var image = Image(241, 8, 0);
        Reset(image, 0, 0x8000);
        Reset(image, 1, 0x8100);
        Reset(image, 2, 0x8100);
        Reset(image, 3, 0x8100);
        byte[] levels = [0xA4, 1, 0xB9, 0, 0x81, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        levels.CopyTo(image, 16);
        new byte[] { 1, 2, 3, 3, 2, 1 }.CopyTo(image, 16 + 256);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Paired(int mapper)
    {
        var image = Image(mapper, 16, 0);
        Reset(image, 0, 0x9010);
        image[16 + 0x7FFE] = 0;
        image[16 + 0x7FFF] = 0x80;
        byte[] boot = [0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xA0, 0, 0xB9, 0x28, 0x90, 0x99, 0, 3, 0xC8, 0xD0, 0xF7, 0x4C, 0, 3];
        byte[] switcher = [0xA9, 0, 0x8D, 0, 0x48, 0xA9, 4, 0xA8, 0x48, 0xEA, 0xEA, 0x29, 3, 0x0A,
            0x8D, 1, 0x48, 0x68, 0x4A, 0x4A, 0x8D, 2, 0x48, 0x4C, 0, 0x80];
        if (mapper == 241)
        {
            switcher.AsSpan(8, 12).Fill(0xEA);
            switcher[21] = 0;
            switcher[22] = 0x80;
        }
        boot.CopyTo(image, 16 + 0x1010);
        switcher.CopyTo(image, 16 + 0x1028);
        var other = 16 + 4 * 32768;
        byte[] setup = [0x78, 0xD8, 0xA2, 255, 0x9A, 0x20, 0, 0x8F, 0xA9, 0, 0x85, 4, 0xEA, 0x4C, 0, 0xF8];
        byte[] run = [0xA2, 0, 0xBD, 14, 0xF8, 0x9D, 0, 5, 0xE8, 0xD0, 0xF7, 0x4C, 0, 5,
            0xA9, 6, 0x20, 0x48, 3, 0x4C, 0, 0x80];
        setup.CopyTo(image, other);
        run.CopyTo(image, other + 0x7800);
        var page = other + 2 * 32768;
        new byte[] { 0x20, 0x80, 0x85, 0x20, 0xC3, 0x85, 0x20, 0, 0x95, 0x4C, 0, 0xF0 }.CopyTo(image, page);
        new byte[] { 0xA9, 4, 0x20, 0x48, 3, 0x4C, 0x10, 0x80 }.CopyTo(image, page + 0x7010);
        return image;
    }

    [Test]
    public void mapper_178_should_extract_both_program_groups_and_skip_the_selection_call()
    {
        // Arrange
        var image = Paired(178);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 178, 178 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0x8000 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 131072 }));
        Assert.That(games[1].ProgramRom.Span.Slice(65536 + 6, 3).ToArray(), Is.EqualTo(new byte[] { 0xEA, 0xEA, 0xEA }));
        Assert.That(games[1].ProgramRom.Span[65536 + 9], Is.EqualTo(0x4C));
    }

    [Test]
    public void mapper_241_should_resolve_a_paired_program_with_a_rewired_switch()
    {
        // Arrange
        var image = Paired(241);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 241, 241 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0x8000 }));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(0x78));
        Assert.That(games[1].ProgramRom.Span[32768], Is.EqualTo(20));
    }

    [Test]
    public void mapper_241_should_isolate_two_self_initializing_programs_with_different_switch_routines()
    {
        // Arrange
        var image = Image(241, 16, 0);
        Reset(image, 0, 0x8000);
        Reset(image, 4, 0xFF00);
        new byte[] { 0xA4, 1, 0xB9, 0, 0x81, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 0x144);
        byte[] boot = [0xA9, 0, 0x8D, 0, 0x48, 0x8D, 1, 0x48, 0x8D, 2, 0x48, 0x8D, 3, 0x48,
            0xA2, 0, 0xBD, 0x80, 0xFF, 0x9D, 0xD1, 1, 0xE8, 0xC9, 0x15, 0xD0, 0xF5, 0x4C, 0xA4, 0x80];
        var second = 16 + 4 * 32768;
        boot.CopyTo(image, second + 0x7F00);
        new byte[] { 9, 4, 0x8D, 0, 0x80, 0x60 }.CopyTo(image, second + 0x7F80);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0xFF00 }));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(16));
    }
}
