using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class JyGroupMenuTests : BoardFixture
{
    [Test]
    public void jy281_should_retain_the_selected_half_and_run_mode_writes_from_ram()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games.All(game => game.MapperNumber == 281 && game.Trainer.IsEmpty), Is.True);
        Assert.That(games.Select(game => game.ProgramRom.Span[262144]), Is.EqualTo(new[] { 32, 0, 32, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 59, 0, 59, 0 }));
        Assert.That(games.All(game => game.CharacterRom.Length == 262144), Is.True);
        Assert.That(games[0].ProgramRom.Span[..262144].IndexOf((ReadOnlySpan<byte>)[0xA9, 0xC0, 0x8D, 0xFF, 1]),
            Is.GreaterThan(0));
        Assert.That(games[2].ProgramRom.Span[..262144].IndexOf((ReadOnlySpan<byte>)[0xA9, 0x80, 0x8D, 0xFF, 1]),
            Is.GreaterThan(0));
        Assert.That(games[3].ProgramRom.Span[..262144].IndexOf((ReadOnlySpan<byte>)[0xA9, 15, 0x8D, 3, 0x80]),
            Is.GreaterThan(0));
        Assert.That(games.All(game => game.ResetVector >= 0xE000), Is.True);
        Assert.That(games[0].ProgramRom.Span[games[0].ProgramOffset(games[0].ResetVector)], Is.EqualTo(0x78));
    }

    [Test]
    public void jy281_should_reject_switch_code_outside_the_copied_menu()
    {
        // Arrange
        var image = Menu();
        image[16 + 262144 - 128 + 6] = 3;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Menu()
    {
        var image = Image(281, 32, 64);
        byte[] start = [0xA9, 0x1A, 0x8D, 0, 0xD0, 0xA9, 9, 0x8D, 0, 0x80, 0xA0, 0,
            0xB9, 0, 0x90, 0x99, 0, 2, 0xB9, 0, 0x91, 0x99, 0, 3, 0xB9, 0, 0x92, 0x99, 0, 4,
            0xB9, 0, 0x93, 0x99, 0, 5, 0xC8, 0xD0, 0xE5];
        start.CopyTo(image, 16 + 262144 - 128);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 262144 - 4), 0xFF80);
        byte[] select = [0xA9, 0xC0, 0x8D, 0xFF, 1, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20,
            0xA5, 5, 0xD0, 13, 0xA9, 1, 0x8D, 3, 0xD0, 0xA9, 0x1A, 0x8D, 0, 0xD0, 0x4C, 0x34, 0xE0,
            0xC9, 1, 0xD0, 13, 0xA9, 0, 0x8D, 0, 0xD0, 0xA9, 0, 0x8D, 3, 0xD0, 0x4C, 0x55, 0xFD,
            0xC9, 2, 0xD0, 18, 0xA9, 0x80, 0x8D, 0xFF, 1, 0xA9, 0x1A, 0x8D, 0, 0xD0, 0xA9, 1,
            0x8D, 3, 0xD0, 0x4C, 0x34, 0xE0, 0xA9, 0, 0x8D, 3, 0xD0, 0xA9, 0x1E, 0x8D, 0, 0xD0,
            0xA9, 15, 0x8D, 3, 0x80, 0xA9, 14, 0x8D, 2, 0x80, 0xA9, 0x85, 0x8D, 1, 0xC0, 0x4C, 0, 0xFF];
        select.CopyTo(image, 16 + 9 * 8192 + 4096 + 0xCA);
        image[16 + 524288 + 262144] = 59;
        return image;
    }
}
