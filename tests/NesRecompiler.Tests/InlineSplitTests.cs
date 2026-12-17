using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class InlineSplitTests : BoardFixture
{
    [Test]
    public void mapper_203_should_use_launch_writes_to_their_own_constants_and_ignore_reset_stubs()
    {
        // Arrange
        var image = Image(203, 4, 4);
        var start = 16 + 2 * 16384;
        byte[] launches = [0xA9, 9, 0x8D, 1, 0xE0, 0x4C, 0x21, 0xC0, 0xEA, 0xEA,
            0xA9, 3, 0x8D, 11, 0xE0, 0x4C, 0x22, 0xC0, 0xEA, 0xEA,
            0xA9, 4, 0x8D, 21, 0xE0, 0x4C, 0x23, 0xC0, 0xEA, 0xEA,
            0xA9, 14, 0x8D, 31, 0xE0, 0x4C, 0x24, 0xC0];
        launches.CopyTo(image, start + 0x2000);
        new byte[] { 0xA9, 2, 0x8D, 0xC1, 0xFF, 0x4C, 0x90, 0xF1 }.CopyTo(image, start + 0x3FC0);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC021, 0xC022, 0xC023, 0xC024 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 0, 2, 6 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 24, 0, 16 }));
    }

    [Test]
    public void mapper_203_should_resolve_separate_selector_and_routine_tables()
    {
        // Arrange
        var image = Image(203, 4, 4);
        var start = 16 + 3 * 16384;
        byte[] lookup = [0xA8, 0xB9, 0, 0xE1, 0x85, 1, 0xB9, 4, 0xE1, 0x85, 0, 0x60];
        lookup.CopyTo(image, start + 128);
        new byte[] { 0xE2, 0xE2, 0xE2, 0xE2, 0, 32, 96, 64, 0, 5, 10, 15 }.CopyTo(image, start + 0x2100);
        for (var index = 0; index < 4; index++)
        {
            byte[] code = [0xBD, 8, 0xE1, 0x9D, 8, 0xE1, 9, 0x50, 0x8D, 0, 0x50, 0x4C, (byte)(32 + index), 0xC0];
            code.CopyTo(image, start + 0x2200 + 32 * index);
        }

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC020, 0xC021, 0xC023, 0xC022 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 2, 4, 6 }));
    }

    [Test]
    public void mapper_200_should_collapse_level_variants_in_fixed_size_launch_routines()
    {
        // Arrange
        var image = Image(200, 4, 4, 1);
        var start = 16 + 0x140;
        for (var value = 0; value < 8; value++)
        {
            image[start + value] = (byte)value;
        }
        new byte[] { 0xA9, 4, 0x8D, 0x44, 0xC1, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0x4C, 0x20, 0xC0 }.CopyTo(image, start + 16);
        new byte[] { 0xA9, 5, 0x8D, 0x45, 0xC1, 0xA9, 0, 0x8D, 0xFF, 7, 0x4C, 0x32, 0xC0 }.CopyTo(image, start + 32);
        new byte[] { 0xA9, 5, 0x8D, 0x45, 0xC1, 0xA9, 4, 0x8D, 0xFF, 7, 0x4C, 0x51, 0xC0 }.CopyTo(image, start + 48);
        new byte[] { 0xA9, 3, 0x8D, 0x43, 0xC1, 0xA9, 0, 0x8D, 0xFF, 7, 0x4C, 0x21, 0xC0 }.CopyTo(image, start + 64);
        new byte[] { 0xA9, 2, 0x8D, 0x42, 0xC1, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0x4C, 0x22, 0xC0 }.CopyTo(image, start + 80);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC020, 0xC032, 0xC021, 0xC022 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, false, true, true }));
    }
}
