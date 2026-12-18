using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3PairMenuTests : BoardFixture
{
    [Test]
    public void mapper_291_should_follow_the_ram_copy_table_and_preserve_internal_page_switches()
    {
        // Arrange
        var image = Pair();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 291, 291 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xF022, 0xE055 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 52, 0 }));
        var console = DendyConsole.PowerOn(games[0]);
        console.Write(0x6000, 0x64);
        Assert.That(Bank(console, 0x8000), Is.EqualTo(8));
        console.Write(0x6000, 0xC0);
        Assert.That(Bank(console, 0x8000), Is.Zero);
    }

    [Test]
    public void mapper_291_should_only_need_the_reachable_transfer_before_the_rom_window_ends()
    {
        // Arrange
        var image = Pair();
        var bank = 16 + 0x38000;
        image.AsSpan(bank + 0x1B50, 10).CopyTo(image.AsSpan(bank + 0x1FF6));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(bank + 0x1CA2), 0x9FF6);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(NromCartridge.FromINes(games[1]).ResetVector, Is.EqualTo(0xE055));
    }

    [Test]
    public void mapper_291_should_ignore_page_switches_without_a_pair_of_outer_selections()
    {
        // Arrange
        var image = Pair();
        image[16 + 0x39B51] = 0xC0;

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Pair()
    {
        var image = Image(291, 16, 64);
        image[16 + 262144 + 262144] = 52;
        var bank = 16 + 0x38000;
        byte[] dispatch = [0xA5, 0x52, 0x0A, 0xAA, 0xBD, 0xA0, 0x9C, 0x85, 4, 0xBD, 0xA1, 0x9C,
            0x85, 5, 0xA0, 0, 0xB1, 4, 0x99, 0, 6, 0xC8, 0xC0, 40, 0xD0, 0xF6, 0x4C, 0, 6];
        dispatch.CopyTo(image, bank + 0x1900);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(bank + 0x1CA0), 0x9B20);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(bank + 0x1CA2), 0x9B50);
        byte[] first = [0xA9, 0xC0, 0x8D, 0, 0x60, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20,
            0xA9, 0xC0, 0x8D, 0, 0x60, 0xEA, 0x4C, 0x22, 0xF0];
        first.CopyTo(image, bank + 0x1B20);
        new byte[] { 0xA9, 0x80, 0x8D, 0, 0x60, 0xEA, 0xEA, 0x4C, 0x55, 0xE0 }
            .CopyTo(image, bank + 0x1B50);
        return image;
    }
}
