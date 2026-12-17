using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ParallelLaunchTests : BoardFixture
{
    private byte[] ImageWithParallelLists()
    {
        var image = Image(212, 8, 8);
        byte[] code = [0xA9, 0x20, 0x85, 0, 0xA9, 0xD2, 0x85, 1, 0xA4, 0x17, 0xB1, 0, 0x8D, 1, 4,
            0xA2, 0x18, 0x86, 0, 0xA9, 0xD2, 0x85, 1, 0xA4, 0x17, 0xB1, 0, 0x0A, 0xA8,
            0xB9, 0x20, 0xC9, 0x8D, 6, 4, 0xB9, 0x21, 0xC9, 0x8D, 7, 4,
            0xB9, 0x28, 0xC9, 0x8D, 9, 4, 0xB9, 0x29, 0xC9, 0x8D, 10, 4,
            0x98, 0xAA, 0xBC, 0x18, 0xC9, 0xBD, 0x19, 0xC9, 0x8C, 3, 4, 0x8D, 4, 4];
        code.CopyTo(image, 16 + 0x310);
        new byte[] { 9, 0x80, 10, 0x80, 6, 0xC0, 4, 0x80, 0x40, 0xC0, 0x90, 0xE0, 4, 0x80, 0x70, 0xC0 }
            .CopyTo(image, 16 + 0x920);
        new byte[] { 2, 0, 1, 0, 1, 2, 1, 2 }.CopyTo(image, 16 + 0x1218);
        return image;
    }

    [Test]
    public void mapper_212_should_use_only_referenced_games_and_preserve_a_paired_program_window()
    {
        // Arrange
        var image = ImageWithParallelLists();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8004, 0xC040, 0xE090 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384, 16384 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 48, 8, 16 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, false }));
    }

    [Test]
    public void mapper_212_should_reject_an_index_outside_the_parallel_lists()
    {
        // Arrange
        var image = ImageWithParallelLists();
        image[16 + 0x121A] = 4;

        // Act
        Action split = () => new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_58_should_resolve_the_indexed_eight_byte_records_used_by_the_ram_launcher()
    {
        // Arrange
        var image = Image(58, 8, 8);
        var start = 16 + 16384;
        byte[] code = [0xA2, 0, 0x8E, 0x15, 0x40, 0xA4, 0x18, 0xB1, 0, 0x0A, 0x0A, 0x0A, 0xA8, 0xB9, 0x20, 0xCF,
            0x9D, 0x30, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x60];
        code.CopyTo(image, start + 0x8A0);
        byte[] build = [0xAD, 0x32, 4, 0x8D, 6, 4, 0xAD, 0x33, 4, 0x8D, 8, 4, 0xAD, 0x34, 4, 0x8D, 9, 4,
            0xAD, 0x35, 4, 0x8D, 11, 4, 0xAD, 0x36, 4, 0x8D, 12, 4];
        build.CopyTo(image, start + 0x802);
        new byte[] { 0, 0, 0, 0x4A, 0x80, 0x56, 0xC0, 0, 0, 0, 0, 0xAC, 0x80, 0x10, 0x80, 0,
            0, 0, 0, 0xF8, 0x80, 0x70, 0xC0, 0 }.CopyTo(image, start + 0xF20);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC056, 0x8010, 0xC070 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768, 16384 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 40, 56 }));
    }
}
