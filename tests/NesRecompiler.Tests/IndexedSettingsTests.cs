using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndexedSettingsTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private byte[] AddressMenu()
    {
        var image = Image(204, 8, 8);
        var page = 16 + 16384;
        byte[] select = [0xA5, 6, 0x18, 0x69, 0x9C, 0x85, 0, 0xA5, 7, 0x69, 0xC4, 0x85, 1, 0xA2, 0, 0xA0, 0,
            0xB1, 0, 0x85, 0x23, 0xC8, 0xB1, 0, 0xC8, 0x85, 0x24, 5, 0x23, 0xF0, 4, 0xB1, 0, 0x81, 0x23,
            0xC8, 0xB1, 0, 0x85, 0x26, 0xC8, 0xB1, 0, 0x85, 0x27, 0xC8, 0xB1, 0, 0x85, 0x25];
        select.CopyTo(image, page + 0x43A);
        new byte[] { 0xA4, 0x25, 0x99, 0, 0x80, 0x6C, 0x26, 0 }.CopyTo(image, page + 0x494);
        new byte[] { 0, 0, 0, 3, 0xC0, 0x40, 0xFF, 1, 2, 12, 0x80, 0x12 }.CopyTo(image, page + 0x49C);
        return image;
    }

    [Test]
    public void mapper204_should_recognize_a_mapper58_menu_switched_into_the_second_page()
    {
        // Arrange
        var image = AddressMenu();
        new byte[] { 0x8D, 0x49, 0x80 }.CopyTo(image, 16);
        new byte[] { 0x8D, 0x49, 0x80, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 16384);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(16384));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(games[1].ProgramRom.Span[16384], Is.EqualTo(6));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(16));
    }

    [Test]
    public void mapper204_should_apply_the_optional_ram_write_for_each_address_and_entry()
    {
        // Arrange
        var image = AddressMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC003, 0x7000 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 4 }));
        Assert.That(games[1].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 2, 0x8D, 0xFF, 1, 0x4C, 12, 0x80 }));
    }

    [Test]
    public void mapper300_should_copy_setting_columns_and_follow_the_reset_or_override_jump()
    {
        // Arrange
        var image = Image(300, 8, 8);
        byte[] code = [0x20, 0xB0, 0xC2, 0xA6, 6, 0xBD, 4, 0xD4, 0xAA, 0x9D, 0, 0xF0, 0xC9, 1, 0xF0, 0x10,
            0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA2, 0xFF, 0x9A, 0x6C, 0xFC, 0xFF,
            0xA2, 0xFF, 0x9A, 0xA2, 0, 0x8E, 1, 0x20, 0xA9, 0x10, 0x8D, 0, 0x20, 0x4C, 0x25, 0xE0];
        code.CopyTo(image, 16 + 0x27F);
        new byte[] { 0xA6, 6, 0xBD, 0, 0xD4, 0x8D, 0x30, 1, 0x85, 0xC0, 0xBD, 2, 0xD4, 0x85, 0x59, 0x60 }
            .CopyTo(image, 16 + 0x2B0);
        new byte[] { 0x11, 0x19, 0x23, 0x35, 8, 1 }.CopyTo(image, 16 + 0x1400);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 3 * 16384 - 4), 0xC028);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 0 }));
        Assert.That(games[0].Trainer.Span[..14].ToArray(), Is.EqualTo(new byte[]
            { 0xA9, 0x11, 0x8D, 0x30, 1, 0x85, 0xC0, 0xA9, 0x23, 0x85, 0x59, 0x4C, 0x28, 0xC0 }));
        Assert.That(games[1].Trainer.Span[11..14].ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x25, 0xE0 }));
    }


    private byte[] VectorMenu()
    {
        var image = Image(202, 8, 7);
        byte[] read = [0xA5, 0x92, 0xAA, 0xBD, 0x10, 0xC2, 0x85, 0x94, 0xBD, 0x13, 0xC2, 0x38, 0xE9, 1,
            0x85, 0x95, 0x0A, 0xAA, 0xBD, 0x16, 0xC2, 0x85, 0, 0xE8, 0xBD, 0x16, 0xC2, 0x85, 1, 0x6C, 0, 0];
        read.CopyTo(image, 16 + 0x194);
        new byte[] { 1, 1, 2, 1, 2, 2, 0x30, 0xC2, 0x33, 0xC2 }.CopyTo(image, 16 + 0x210);
        new byte[] { 0x4C, 0x3D, 0xC2, 0xA5, 0x94, 0x38, 0xE9, 1, 0x85, 0x59, 0x4C, 0x3D, 0xC2 }.CopyTo(image, 16 + 0x230);
        byte[] select = [0xA2, 0, 0xBD, 0x67, 0xC2, 0x9D, 0, 4, 0xE8, 0xE0, 6, 0xD0, 0xF5, 0xA5, 0x95,
            0x0A, 0xAA, 0xBD, 0x6D, 0xC2, 0x8D, 1, 4, 0xE8, 0xBD, 0x6D, 0xC2, 0x8D, 2, 4,
            0x78, 0xD8, 0xA2, 0xFF, 0xAD, 2, 0x20, 0x10, 0xFB, 0x4C, 0, 4,
            0x8D, 0xFF, 0xFF, 0x6C, 0xFE, 0xFF, 0x0D, 0x80, 0, 0x80];
        select.CopyTo(image, 16 + 0x23D);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 16384 - 2), 0xC000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 131072 - 2), 0x9876);
        return image;
    }

    [Test]
    public void mapper202_should_preserve_direct_entry_after_a_handler_switches_its_own_bank()
    {
        // Arrange
        var image = VectorMenu();
        new byte[] { 0x8D, 1, 0x80, 0x8D, 1, 0x80, 0x4C, 0x20, 0xE0, 0xEA }.CopyTo(image, 16 + 0x233);

        // Act
        var game = Games(image)[1];

        // Assert
        Assert.That(game.VerticalMirroring, Is.False);
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.Trainer.Span.IndexOf(new byte[] { 0x4C, 0x20, 0xE0 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper202_should_preserve_menu_choice_setup_and_use_the_selected_irq_vector_as_entry()
    {
        // Arrange
        var image = VectorMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x9876, 0x7000, 0x7000 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384, 16384 }));
        Assert.That(games[1].Trainer.Span[1], Is.EqualTo(1));
        Assert.That(games[2].Trainer.Span[1], Is.EqualTo(2));
    }
}
