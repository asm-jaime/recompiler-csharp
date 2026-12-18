using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class WaixingDirectoryTests : BoardFixture
{
    [Test]
    public void waixing_should_keep_referenced_program_banks_and_their_original_reset_vectors()
    {
        // Arrange
        var image = Menu(16, 0x8104, 0x811C);
        Copy(image, 0x8104, 7, [0x6C, 0xFC, 0xFF]);
        Copy(image, 0x811C, 5, [0x6C, 0xFC, 0xFF]);
        new byte[] { 0xA9, 6, 0x20, 0xE8, 1, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 7 * 32768 + 0x5007);
        new byte[] { 0xA9, 7, 0x09, 0x80, 0x20, 0xE8, 1, 0x4C, 0x45, 0x80 }
            .CopyTo(image, 16 + 6 * 32768 + 0x5006);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 178, 0 }));
        var game = games[0];
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(4 * 32768));
        Assert.That(game.ProgramRom.Span[32768], Is.Zero);
        Assert.That(game.ProgramRom.Span[2 * 32768], Is.EqualTo(24));
        Assert.That(game.ProgramRom.Span[3 * 32768], Is.EqualTo(28));
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(game.ProgramRom.Span[(3 * 32768 - 4)..]),
            Is.EqualTo(0xD006));
        Assert.That(game.Trainer.Span.IndexOf(image.AsSpan(16 + 0x200, 16)), Is.GreaterThan(0));
        Assert.That(game.Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 7, 0x20, 0xE8, 1, 0x4C, 7, 0xD0]),
            Is.GreaterThan(0));
    }

    [Test]
    public void waixing_should_follow_both_copy_lengths_and_keep_distinct_mode_arguments()
    {
        // Arrange
        var image = Menu(16, 0x8106, 0x810A, 0x8132);
        byte[] arguments = [0xA9, 3, 0xD0, 2, 0xA2, 2, 0x8D, 15, 1, 0x8D, 18, 1,
            0x8E, 17, 1, 0xA9, 0, 0x8D, 0, 0x20];
        arguments.CopyTo(image, 16 + 0x106);
        Copy(image, 0x811A, 7, [0x6C, 0xFC, 0xFF]);
        image[16 + 0x125] = 0xD0;
        byte[] mode = [0xA9, 6, 0x8D, 0xFE, 7, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x8D, 0x15, 0x40,
            0xA9, 1, 0x85, 0x42, 0xA9, 0, 0x85, 0x43, 0xA9, 0x80, 0x85, 0x44, 0x20, 0, 0x84,
            0xA0, 0, 0xB9, 0x5F, 0x81, 0x99, 0, 3, 0xC8, 0xD0, 0xF7, 0x4C, 0, 3,
            0xA9, 2, 0x20, 0xE8, 1, 0x4C, 0, 0xC4];
        mode.CopyTo(image, 16 + 0x132);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 28, 28, 8 }));
        Assert.That(games[0].Trainer.Span[1], Is.EqualTo(3));
        Assert.That(games[1].Trainer.Span[9], Is.EqualTo(2));
        Assert.That(games[2].CharacterRom.Span[0], Is.EqualTo(4));
        Assert.That(games[2].Trainer.Span[1], Is.EqualTo(6));
    }

    [Test]
    public void waixing_should_bound_paged_cursor_tables_before_unreferenced_handlers()
    {
        // Arrange
        var image = Menu(16, 0x8118, 0x8130, 0x8118, 0x8130);
        new byte[] { 0xA6, 0x28, 0xBD, 0xFD, 0x80, 0x65, 0x14 }.CopyTo(image, 16 + 0xDB);
        image[16 + 0xFF] = 2;
        Copy(image, 0x8118, 4, [0x4C, 0x52, 0x90]);
        Copy(image, 0x8130, 2, [0x6C, 0xFC, 0xFF]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 8 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9052, 0xD002 }));
    }

    [Test]
    public void waixing_should_read_copied_handlers_and_remove_identical_cursor_links()
    {
        // Arrange
        var image = Menu(16, 0x8106, 0x811E, 0x8106);
        Copy(image, 0x8106, 4, [0x4C, 0x52, 0x90]);
        Copy(image, 0x811E, 2, [0x6C, 0xFC, 0xFF]);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 16, 8 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9052, 0xD002 }));
    }

    [Test]
    public void waixing_should_distinguish_modes_that_share_one_program_and_store_startup_arguments()
    {
        // Arrange
        var image = Menu(16, 0x8104, 0x8108);
        byte[] modes = [0xA9, 0x15, 0xD0, 2, 0xA9, 0x16, 0x8D, 0xFE, 7, 0x20, 0, 0x83,
            0xA0, 0, 0xB9, 0x20, 0x81, 0x99, 0, 3, 0xC8, 0xC0, 16, 0xD0, 0xF5, 0x4C, 0, 3,
            0xA9, 1, 0x20, 0xE8, 1, 0x4C, 0, 0xC4];
        modes.CopyTo(image, 16 + 0x104);
        Graphics(image);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games.All(game => game.ResetVector == 0x7000), Is.True);
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 8, 8 }));
        Assert.That(games[0].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0x15, 0x8D, 0xFE, 7, 0x4C, 0, 0xC4 }));
        Assert.That(games[1].Trainer.Span[1], Is.EqualTo(0x16));
    }

    [Test]
    public void waixing_should_unscramble_a_transposed_dump_only_when_the_original_vectors_are_invalid()
    {
        // Arrange
        var image = Transposed();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 64, 32, 4, 96 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9001, 0x9002, 0x9100, 0x9200 }));
    }

    [Test]
    public void waixing_should_use_normal_bank_order_with_valid_vectors_on_both_layouts()
    {
        // Arrange
        var image = Transposed();
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 3 * 32768 - 2), 0x8050);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 2 * 32768 - 2), 0x8051);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 4, 16, 12 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8050, 0x8051, 0x9100, 0x9200 }));
    }

    [Test]
    public void waixing_should_not_guess_a_collection_from_a_branch_table_without_a_switch_service()
    {
        // Arrange
        var image = Menu(16, 0x8104, 0x811C);
        Copy(image, 0x8104, 4, [0x4C, 0x52, 0x90]);
        Copy(image, 0x811C, 2, [0x6C, 0xFC, 0xFF]);
        image[16 + 0x200] = 0;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Menu(int banks, params ushort[] entries)
    {
        var image = Image(178, banks * 2, 0);
        byte[] select = [0xA5, 0x14, 0x0A, 0xA8, 0xB9, 0, 0x81, 0x85, 0x24, 0xB9, 1, 0x81, 0x85, 0x25, 0x6C, 0x24, 0];
        select.CopyTo(image, 16 + 0xE0);
        for (var index = 0; index < entries.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 0x100 + index * 2), entries[index]);
        }
        byte[] service = [0x48, 0x29, 0xFC, 0x4A, 0x4A, 0x8D, 2, 0x48, 0x68, 0x29, 3, 0x0A, 0x8D, 1, 0x48, 0x60];
        service.CopyTo(image, 16 + 0x200);
        for (var bank = 1; bank < banks; bank++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + bank * 32768 + 32764), (ushort)(0xD000 + bank));
        }
        return image;
    }

    private void Copy(byte[] image, ushort address, byte bank, byte[] jump)
    {
        var source = address + 16;
        byte[] copy = [0xA2, 0, 0xBD, (byte)source, (byte)(source >> 8), 0x9D, 0, 7, 0xE8, 0xE0, 32, 0x90,
            0xF5, 0x4C, 0, 7, 0xA9, bank, 0x20, 0xE8, 1, .. jump];
        copy.CopyTo(image, 16 + address - 0x8000);
    }

    private void Graphics(byte[] image)
    {
        byte[] loader = [0xA2, 0, 0xBD, 0x0E, 0x83, 0x9D, 0, 6, 0xE8, 0xD0, 0xF7, 0x4C, 0, 6,
            0x20, 0, 0x85, 0xA9, 0, 0x8D, 2, 0x48, 0xA9, 4, 0x8D, 1, 0x48,
            0xA9, 0, 0x85, 0x53, 0xA9, 0x80, 0x85, 0x54, 0xA2, 32, 0xA0, 0];
        loader.CopyTo(image, 16 + 0x300);
    }

    private byte[] Transposed()
    {
        var image = Menu(32, 0x8104, 0x811C);
        Copy(image, 0x8104, 4, [0x4C, 0, 0x91]);
        Copy(image, 0x811C, 3, [0x4C, 0, 0x92]);
        byte[] first = [0xA4, 0x14, 0xB9, 0x40, 0x83, 0x19, 0x42, 0x83, 0x4C, 0x20, 0x83];
        first.CopyTo(image, 16 + 0x300);
        byte[] run = [0x85, 0x2A, 0xA0, 0, 0xB9, 0x30, 0x83, 0x99, 0, 2, 0xC8, 0xD0, 0xF7, 0x4C, 0, 2,
            0xA5, 0x2A, 0x20, 0xE8, 1, 0x6C, 0xFE, 0xFF];
        run.CopyTo(image, 16 + 0x320);
        new byte[] { 2, 1, 0, 0 }.CopyTo(image, 16 + 0x340);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 17 * 32768 - 2), 0x9001);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 9 * 32768 - 2), 0x9002);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
