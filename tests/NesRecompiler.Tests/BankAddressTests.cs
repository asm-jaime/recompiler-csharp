using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BankAddressTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void mapper287_should_read_the_active_directory_and_follow_both_fixed_and_mmc3_selections()
    {
        // Arrange
        var image = DirectoryMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 131072, 131072 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 48, 32, 0 }));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xFFC0));
        Assert.That(games[1].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 9, 0x8D, 0xF2, 1, 0x4C, 0x2B, 0xFD }));
        Assert.That(games[2].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 7, 0x8D, 0x47, 1, 0x4C, 0x8E, 0xFA }));
    }

    [Test]
    public void mapper61_should_keep_local_programs_after_the_table_of_switched_pairs()
    {
        // Arrange
        var image = Pairs();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 20, 28, 28 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8000, 0xA911, 0x9888, 0xC4F8 }));
    }

    private byte[] Pairs()
    {
        var image = Image(61, 16, 0);
        var menu = 16 + 14 * 16384;
        new byte[] { 0xA5, 0x60, 0xC9, 2, 0xD0, 3, 0x4C, 0x88, 0x98, 0xC9, 3, 0xD0, 3, 0x4C, 0xF8, 0xC4,
            0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0x54, 0xA8, 0x99, 0x80, 3, 0xE8, 0xC8, 0xC0, 8, 0x90, 0xF4,
            0x4C, 0x80, 3 }.CopyTo(image, menu + 0x2810);
        new byte[] { 1, 0, 0x8D, 12, 0x80, 0x4C, 0, 0x80, 2, 0, 0x8D, 13, 0x80, 0x4C, 0x11, 0xA9 }
            .CopyTo(image, menu + 0x2852);
        return image;
    }

    private byte[] DirectoryMenu()
    {
        var image = Image(287, 32, 64);
        var bank = 16 + 5 * 8192;
        new byte[] { 0xA5, 0x33, 0x0A, 0x48, 0xA8, 0xB1, 0x82, 0x0A, 0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 0,
            0x20, 0x85, 0xB8, 0x68, 0xA8, 0xC8, 0xB1, 0x82, 0x8D, 1, 4 }.CopyTo(image, bank + 0x16FD);
        new byte[] { 0xB9, 0xE0, 0xB8, 0x9D, 0, 4, 0xC8, 0xE8, 0xE0, 16, 0xD0, 0xF4, 0x60 }.CopyTo(image, bank + 0x1885);
        new byte[] { 0x0A, 0x0A, 0x0A, 0x18, 0xE9, 7, 0xA8, 0xB9, 0xB0, 0xB8, 0xD0, 5, 0xA0, 1, 0x84, 0x48, 0x88,
            0xC8, 0xA2, 0, 0xB9, 0xB0, 0xB8, 0x95, 0x80, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF5 }.CopyTo(image, bank + 0x185F);
        new byte[] { 1, 3, 2, 0x80, 0xB9, 0, 0, 0, 2, 1, 0, 0x90, 0xB9 }.CopyTo(image, bank + 0x18B0);
        new byte[] { 0xA2, 16, 0xBD, 0x90, 0xBC, 0x9D, 0, 6, 0xCA, 0x10, 0xF7, 0x20, 0, 6, 0xD0, 6,
            0xA9, 1, 0x20, 0x5F, 0xB8, 0x60, 0xA9, 2, 0x20, 0x5F, 0xB8, 0x60 }.CopyTo(image, bank + 0x1C70);
        new byte[] { 0xA9, 4, 0x8D, 4, 0x68, 0xAE, 0x90, 0xBC, 0x8D, 0, 0x68, 0xE0, 0xA9, 0x60 }.CopyTo(image, bank + 0x1C90);
        new byte[] { 1, 0, 2, 9, 0, 7 }.CopyTo(image, bank + 0x1980);
        new byte[] { 0xA9, 0, 0x8D, 0x47, 1, 0x4C, 0x8E, 0xFA }.CopyTo(image, bank + 0x18E0);
        new byte[] { 0xA9, 0, 0x8D, 0x0B, 0x68, 0x6C, 0xFC, 0xFF }.CopyTo(image, bank + 0x18F0);
        new byte[] { 0xA9, 1, 0x8D, 0xF2, 1, 0x8D, 2, 0x68, 0x6C, 0xFC, 0xFF }.CopyTo(image, bank + 0x1900);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 26 * 16384 - 4), 0xFFC0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 24 * 16384 - 4), 0xFD2B);
        return image;
    }

    [Test]
    public void mapper287_should_retain_the_subgroup_switch_when_the_game_uses_indexed_outer_writes()
    {
        // Arrange
        var image = DirectoryMenu();
        new byte[] { 8, 9, 11, 0xEA, 0xEA, 0xAA, 0x9D, 0, 0x61, 0x28, 0x60 }
            .CopyTo(image, 16 + 26 * 16384 - 24);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(287));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(131072));
        Assert.That(game.ProgramRom.Span[0], Is.EqualTo(48));
        Assert.That(game.Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0, 0x8D, 0x0B, 0x68, 0x4C, 0xC0, 0xFF }));
    }

    [Test]
    public void mapper61_should_keep_the_graphics_copy_service_without_the_shared_menu()
    {
        // Arrange
        var image = GraphicsPairs();

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(61));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(game.ProgramRom.Span[32768], Is.EqualTo(24));
        Assert.That(game.Trainer.Span[..6].ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, 0x80, 0x8D, 1, 0x80 }));
        Assert.That(game.Trainer.Span.Slice(50, 3).ToArray(), Is.EqualTo(new byte[] { 0x8D, 0, 0x80 }));
        Assert.That(game.ProgramRom.Span.Slice(32768 - 59, 3).ToArray(), Is.EqualTo(new byte[] { 0xB9, 2, 0x70 }));
    }

    [Test]
    public void single_mapper61_game_with_a_graphics_trainer_should_bypass_split()
    {
        // Arrange
        var program = Image(61, 4, 0);
        var image = new byte[program.Length + 512];
        program.AsSpan(0, 16).CopyTo(image);
        image[6] |= 4;
        program.AsSpan(16).CopyTo(image.AsSpan(528));

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] GraphicsPairs()
    {
        var image = Pairs();
        new byte[] { 0x8D, 15, 0x80, 0xA0, 0x40, 0xB9, 0xFF, 0x7F, 0x99, 14, 1, 0x88, 0xD0, 0xF7, 0x60 }
            .CopyTo(image, 16 + 10 * 16384 - 64);
        new byte[] { 0x8D, 14, 0x80, 0xAD, 0, 1, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 9, 0x80, 0x8D, 0x2D, 1, 0x8C,
            0x2C, 1, 0x8C, 1, 0x20, 0x8C, 6, 0x20, 0x8C, 6, 0x20, 0xB9, 0, 0x80, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF7,
            0xEE, 0x2D, 1, 0xAD, 0x2D, 1, 0x29, 31, 0xD0, 0xED, 0x8D, 12, 0x80, 0x68, 0xA8, 0xAD, 0, 1, 0x60 }
            .CopyTo(image, 16 + 14 * 16384);
        return image;
    }

    [Test]
    public void mapper61_should_initialize_the_cached_graphics_page_before_the_first_request()
    {
        // Arrange
        var image = GraphicsPairs();
        new byte[] { 0xA9, 0xFF, 0x8D, 0, 1, 0x8D, 0x60, 1, 0x8D, 0xFF, 4 }.CopyTo(image, 16 + 14 * 16384 + 0x2739);
        new byte[] { 0xCD, 0, 1, 0xF0, 0x16, 0x8D, 0, 1 }.CopyTo(image, 16 + 10 * 16384 - 48);

        // Act
        var game = Games(image)[0];

        // Assert
        Assert.That(game.Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0xFF, 0x8D, 0, 1, 0x4C, 0, 0x80 }));
        Assert.That(game.ProgramRom.Span.Slice(32768 - 59, 3).ToArray(), Is.EqualTo(new byte[] { 0xB9, 7, 0x70 }));
    }
}
