using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FixedSelectorTests : BoardFixture
{
    [Test]
    public void mapper520_should_follow_the_two_vrc4_character_register_initializers_to_separate_program_halves()
    {
        // Arrange
        var image = Image(520, 32, 0);
        var second = 16 + 16 * 16384;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(second - 4), 0xFF40);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(image.Length - 4), 0xFF40);
        byte[] registers = [0x8E, 0, 0xB4, 0xE8, 0x8E, 8, 0xB4, 0xE8, 0x8E, 0, 0xC4, 0xE8, 0x8E, 8, 0xC4, 0xE8,
            0x8E, 0, 0xD4, 0xE8, 0x8E, 8, 0xD4, 0xE8, 0x8E, 0, 0xE4, 0xE8, 0x8E, 8, 0xE4, 0x60];
        byte[] choice = [0x8A, 0x29, 1, 0xF0, 3, 0x4C, 0, 3, 0x8A, 0x29, 2, 0xF0, 3, 0x4C, 0x20, 0xC9];
        choice.CopyTo(image, second + 0x3C100);
        byte[] bank = [0xA2, 0xF0, 0x20, 0x19, 3, 0x4C, 0x30, 0xFF, 0xA2, 0xF0, 0x20, 0x19, 3, 0xAD, 0xFA, 0xFF,
            0x8D, 0, 4, 0xA2, 0xF8, 0x20, 0x19, 3, 0x60];
        bank.CopyTo(image, second + 0x3C120);
        registers.CopyTo(image, second + 0x3C120 + bank.Length);
        new byte[] { 0x4C, 0x21, 0xC1 }.CopyTo(image, second - 0xD0);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 262144, 262144 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 32 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF30, 0xC920 }));
        Assert.That(games.All(game => game.MapperNumber == 520));
    }

    [Test]
    public void mapper230_should_split_the_power_on_game_and_the_compressed_reset_collection()
    {
        // Arrange
        var image = Image(230, 40, 0);
        var second = 16 + 8 * 16384;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(second - 4), 0xC042);
        byte[] launch = [0x48, 0xA9, 0, 0x8D, 0, 0x80, 0x68, 0x48, 0x0A, 0xA8, 0xB9, 0, 0x82,
            0x85, 0, 0xB9, 1, 0x82, 0x85, 1, 0x68, 0x48, 0xA8, 0xB9, 4, 0x82, 0x85, 0x30];
        launch.CopyTo(image, second + 0x100);
        new byte[] { 0x68, 0xA8, 0xB9, 6, 0x82 }.CopyTo(image, second + 0x100 + 39);
        new byte[] { 0x8E, 0, 0x80, 0, 0 }.CopyTo(image, second + 0x100 + 72);
        new byte[] { 0, 0x81, 0x10, 0x81, 4, 4, 0x62, 0x23, 0xFF }.CopyTo(image, second + 0x200);
        new byte[] { 0, 0, 1, 0x45, 0xFF }.CopyTo(image, second + 4 * 16384 + 0x100);
        new byte[] { 0, 0, 1, 0x82, 0xFF }.CopyTo(image, second + 4 * 16384 + 0x110);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(second + 3 * 16384 - 2), 0x8123);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(second + 4 * 16384 - 2), 0xC456);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC042, 0x8123, 0xC456 }));
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 2, 0, 0 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(0x45));
        Assert.That(games[2].CharacterRom.Span[0], Is.EqualTo(0x82));
    }

    private byte[] Supervision(bool menuFirst, bool missingId = false)
    {
        var image = Image(53, 18, 0);
        var menu = 16;
        var first = 16 + 32768;
        if (!menuFirst)
        {
            menu += 262144;
            first = 16;
        }
        new byte[] { 0x8E, 0, 0x60, 0xAD, 0, 0x70, 0x85, 0, 0xAD, 1, 0x70, 0x85, 1,
            0x8E, 9, 1, 0xA0, 0, 0xB9, 0, 0x83, 0xC5, 0, 0xD0, 0x1B, 0xB9, 1, 0x83, 0xC5, 1 }
            .CopyTo(image, menu + 0x40);
        new byte[] { 0xBD, 0x42, 1, 0x19, 2, 0x83, 9, 0x10, 0xAA }.CopyTo(image, menu + 0x100);
        new byte[] { 0x8E, 0, 0x60, 0x6C, 0xFC, 0xFF }.CopyTo(image, menu + 0x150);
        new byte[] { 0x44, 0x24, 0x20, 0, 0x19, 0x53, 0, 0 }.CopyTo(image, menu + 0x300);
        new byte[] { 0x19, 0x53 }.CopyTo(image, first + 131072 - 4096);
        if (!missingId)
        {
            new byte[] { 0x44, 0x24 }.CopyTo(image, first + 262144 - 4096);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(first + 131072 - 4), 0xC040);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(first + 262144 - 4), 0xC450);
        return image;
    }

    [Test]
    public void mapper53_should_match_program_signatures_and_flags_with_the_menu_at_either_end()
    {
        // Arrange
        var front = Supervision(true);
        var back = Supervision(false);
        var splitter = new CartridgeSplitter();

        // Act
        var games = splitter.Split(front).Select(image => NromCartridge.FromINes(image)).ToArray();
        var other = splitter.Split(back).Select(image => NromCartridge.FromINes(image)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC040, 0xC450 }));
        Assert.That(other.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC040, 0xC450 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
        Assert.That(other.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false }));
        Assert.That(games.All(game => game.MapperNumber == 2 && game.Submapper == 1 && game.ProgramRom.Length == 131072));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(4));
        Assert.That(other[0].ProgramRom.Span[0], Is.Zero);
    }

    [Test]
    public void mapper53_should_reject_missing_program_signatures()
    {
        // Arrange
        var image = Supervision(true, true);
        var splitter = new CartridgeSplitter();

        // Act
        Action split = () => splitter.Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper242_should_resolve_big_endian_ram_launch_addresses_in_the_initial_fixed_bank()
    {
        // Arrange
        var image = Image(242, 16, 0, 3);
        var menu = 16 + 7 * 16384;
        new byte[] { 0xA2, 0, 0xBD, 0, 0xE2, 0x9D, 0, 3, 0xBD, 0, 0xE3, 0x9D, 0, 4, 0xE8, 0xD0, 0xF1,
            0x4C, 0x20, 4 }.CopyTo(image, menu + 0x2200);
        new byte[] { 0xE6, 0, 0xE5, 0x10 }.CopyTo(image, menu + 0x2290);
        byte[] select = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0x90, 3, 0x85, 1, 0xC8, 0xB9, 0x90, 3, 0x85, 0,
            0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        select.CopyTo(image, menu + 0x2330);
        new byte[] { 0xA9, 6, 0x8D, 0xB8, 1, 0x4C, 0x01, 0xC0 }.CopyTo(image, menu + 0x2510);
        new byte[] { 0xA9, 4, 0x8D, 0xFF, 7, 0x8D, 0x22, 0xF2, 0x4C, 0x30, 0xC1 }.CopyTo(image, menu + 0x2600);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 131072, 131072 }));
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 242, 242 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x7000 }));
        Assert.That(games[0].Trainer.Span[..11].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 4, 0x8D, 0xFF, 7, 0x8D, 0x22, 0xF2, 0x4C, 0x30, 0xC1 }));
        var console = DendyConsole.PowerOn(games[1]);
        console.Write(0xF200, 0);
        Assert.That(console.Read(0xC000), Is.EqualTo(14));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 6, 0x8D, 0xB8, 1, 0x4C, 1, 0xC0 }), Is.GreaterThan(0));
    }
}
