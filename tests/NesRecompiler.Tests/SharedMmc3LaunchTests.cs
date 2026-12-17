using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SharedMmc3LaunchTests : BoardFixture
{
    [Test]
    public void mapper_52_should_resolve_a_launcher_and_order_table_loaded_from_pattern_memory()
    {
        // Arrange
        var image = Image(52, 32, 64);
        Word(image, 262144 - 4, 0xC500);
        Word(image, 393216 - 4, 0xDA00);
        Word(image, 524288 - 4, 0xE095);
        byte[] reader = [0xA0, 0, 0xA9, 0, 0x85, 0x10, 0xA9, 4, 0x85, 0x11, 0xA9, 0, 0x8D, 6, 0x20,
            0xA9, 0, 0x8D, 6, 0x20, 0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, 0x10, 0xC8, 0xD0, 0xF8,
            0xE6, 0x11, 0xA5, 0x11, 0xC9, 8, 0xD0, 0xF0, 0x4C, 0, 4];
        byte[] choices = [0xA9, 0xEA, 0x8D, 0, 0x68, 0x6C, 0xFC, 0xFF, 0xA9, 0x91, 0x8D, 2, 0x68,
            0x4C, 0x18, 0xFF, 0xA9, 0xFB, 0x8D, 1, 0x68, 0x6C, 0xFC, 0xFF, 0xC8, 4, 0xC0, 4, 0xD0, 4, 0xD8, 4];
        reader.CopyTo(image, 16 + 0x3C510);
        choices.CopyTo(image, 16 + 524288 + 0xC0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF18, 0xDA00, 0xE095 }));
    }

    [Test]
    public void mapper_52_should_follow_the_reset_guard_for_a_game_sharing_the_selector_bank()
    {
        // Arrange
        var image = Image(52, 32, 64);
        Word(image, 262144 - 4, 0xEA00);
        Word(image, 524288 - 4, 0xFA10);
        byte[] guard = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xA5, 0x12, 0xC9, 0x66, 0xD0, 3, 0x4C, 5, 0xC1];
        byte[] selector = [0xAD, 8, 3, 0xD0, 10, 0x20, 0, 0xEA, 0xA9, 0x66, 0x85, 0x12,
            0x6C, 0xFC, 0xFF, 0x20, 0x15, 0xEC, 0x4C, 0, 4, 0xA2, 0, 0xBD, 0x23, 0xEC,
            0x9D, 0, 4, 0xE8, 0xE0, 0x30, 0xD0, 0xF5, 0x60, 0xA9, 0xA2, 0x8D, 0, 0x68, .. ClearRam()];
        guard.CopyTo(image, 16 + 0x3EA00);
        selector.CopyTo(image, 16 + 0x3EC00);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xC105));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xFA10));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(32));
    }

    [Test]
    public void mapper_52_should_keep_direct_and_conditional_register_choices_in_order()
    {
        // Arrange
        var image = Image(52, 32, 64);
        Word(image, 393216 - 4, 0xD020);
        Word(image, 524288 - 4, 0xE200);
        byte[] selector = [0x8D, 0, 0xE0, 0x85, 0x10, 0x4C, 0xAF, 0xFF, 0x20, 0x10, 7, 0x4C, 0, 4,
            0xA2, 0, 0xBD, 0x1E, 7, 0x9D, 0, 4, 0xE8, 0xE0, 0x50, 0xD0, 0xF5, 0x60, 0xA2, 0xEA,
            0xAD, 6, 2, 0xC9, 1, 0xF0, 2, 0xA2, 0xFB, 0x8E, 0, 0x68, .. ClearRam()];
        selector.CopyTo(image, 16 + 0x22000);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFFAF, 0xD020, 0xE200 }));
        Assert.That(games.Select(game => game.ProgramRom.Length / 1024), Is.EqualTo(new[] { 256, 128, 128 }));
    }

    [Test]
    public void mapper_52_should_match_ram_branch_targets_to_handlers_and_restore_the_inline_choice()
    {
        // Arrange
        var image = Image(52, 32, 64);
        Word(image, 131072 - 4, 0xEA12);
        Word(image, 393216 - 4, 0xE516);
        Word(image, 524288 - 4, 0xF200);
        byte[] selector = [0xAD, 2, 4, 0xC9, 1, 0xD0, 0x13, 0x20, 0x21, 0x80, 0xA9, 0x80, 0x8D, 1, 0xA0,
            0xA9, 0xD9, 0x8D, 0, 0x68, 0x4C, 0, 0xF2, 0x4C, 0, 0xC0, 0x20, 0, 0x82, 0x4C, 0, 6,
            0xA2, 0, 0xBD, 0x0E, 0x82, 0x9D, 0, 6, 0xE8, 0xE0, 0x80, 0xD0, 0xF5, 0x60,
            0xAD, 2, 4, 0xC9, 0, 0xF0, 12, 0xC9, 2, 0xF0, 16,
            0xA9, 0xFB, 0x8D, 0, 0x68, 0x4C, 35, 6, 0xA9, 0xC8, 0x8D, 0, 0x68, 0x4C, 35, 6,
            0xA9, 0xEA, 0x8D, 0, 0x68, 0x4C, 35, 6, 0xA9, 0x80, 0x8D, 1, 0xA0, .. ClearRam()];
        selector.CopyTo(image, 16 + 0x101E0);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 16, 32, 48 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xEA12, 0xF200, 0xE516, 0xF200 }));
    }

    private byte[] ClearRam() => [0xA0, 0, 0xA2, 0, 0xA9, 0, 0x95, 0, 0x9D, 0, 1, 0x9D, 0, 2, 0x9D, 0, 3,
        0x9D, 0, 6, 0x9D, 0, 5, 0x9D, 0, 7, 0xCA, 0xD0, 0xE9, 0x6C, 0xFC, 0xFF];

    private void Word(byte[] image, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + offset), (ushort)value);

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
}
