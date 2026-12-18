using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ChipTextTests : BoardFixture
{
    [Test]
    public void mapper212_should_split_adjacent_bank_and_entry_columns_without_losing_shared_program_entries()
    {
        // Arrange
        var image = Image(212, 2, 2);
        byte[] select = [0xA6, 0x2E, 0xBD, 3, 0xD4, 0x85, 0x2A, 0xBD, 6, 0xD4, 0x85, 0x2B, 0xBD, 0, 0xD4, 0x18,
            0x69, 0x12, 0xAA, 0xA5, 0x2D, 0xA4, 0x2F, 0x4C, 0x20, 0, 0x9D, 0, 0x80, 0x8E, 0, 0x50, 0x6C, 0x2A, 0];
        select.CopyTo(image, 16 + 0x1000);
        new byte[] { 0, 0, 1, 0x44, 0x48, 0xC0, 0xFF, 0xFF, 0xDF }.CopyTo(image, 16 + 0x1400);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFF44, 0xFF48, 0xDFC0 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 0, 2 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 0, 8 }));
    }

    private byte[] AddressCollection()
    {
        var image = Image(63, 128, 0);
        for (var chip = 0; chip < 2; chip++)
        {
            var menu = 16 + chip * 1048576;
            new byte[] { (byte)chip, 2, 0xAA, 0xAA, 0x40, 0xD0, 0x50, 0xD0 }.CopyTo(image, menu + 0x1000);
            new byte[] { 0x41, 0x42, 0x24, 1, 1, 0xEA }.CopyTo(image, menu + 0x1040);
            new byte[] { 0x43, 0x24, 2, 0, 0xA9, 7, 0x85, 0x22, 0xEA }.CopyTo(image, menu + 0x1050);
            new byte[] { 0, 8, 0x12 }.CopyTo(image, menu + 0x2800);
            new byte[] { 0, 0xB0, 0xB0 }.CopyTo(image, menu + 0x2830);
            byte[] select = [0xA6, 0x2F, 0xBD, 0, 4, 0x18, 0x69, 0x80, 0x85, 1, 0x69, 4, 0x85, 0x2B, 0xBD, 0, 6,
                0xAA, 0xBD, 0, 0xE8, 0x18, 0x65, 0x40, 0x85, 0x2A, 0xBD, 0x30, 0xE8, 0x85, 0];
            select.CopyTo(image, menu + 0x2100);
            byte[] labels = [0x98, 0x0A, 0xA8, 0xB9, 2, 0xD0, 0x85, 0, 0xB9, 3, 0xD0, 0x85, 1, 0xA0, 0,
                0xB1, 0, 0xC9, 0x24, 0xF0, 3, 0xC8, 0xD0, 0xF7, 0xC8, 0x68, 0xAA, 0xB1, 0, 0x9D, 0, 6];
            labels.CopyTo(image, menu + 0x2200);
            new byte[] { 0xB1, 0, 0x9D, 0x40, 7, 0xC9, 0xEA, 0xF0, 4, 0xE8, 0xC8, 0xD0, 0xF3 }
                .CopyTo(image, menu + 0x2280);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(menu + 3 * 16384 - 4), 0xC100);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(menu + 6 * 16384 - 4), 0x8234);
            image[menu + 44 * 16384 + 8192] = (byte)(7 + chip);
        }
        return image;
    }

    [Test]
    public void mapper63_should_read_each_chip_directory_and_separate_graphics_halves_and_startup_code()
    {
        // Arrange
        var image = AddressCollection();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 8, 132, 136 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768, 16384, 32768 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true, false, true }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 7, 88, 8, 216 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC100, 0x7000, 0xC100, 0x7000 }));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 7, 0x85, 0x22, 0x4C, 0x34, 0x82 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void mapper63_should_follow_the_branch_that_assigns_odd_selectors_to_the_lower_graphics_half()
    {
        // Arrange
        var image = AddressCollection();
        byte[] source = [0xBD, 0, 6, 0x29, 1, 0xD0, 4, 0xA9, 0xA0, 0xD0, 2, 0xA9, 0x80, 0x85, 0x21];
        source.CopyTo(image, 16 + 0x2300);
        source.CopyTo(image, 16 + 1048576 + 0x2300);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 88, 7, 216, 8 }));
    }

    [Test]
    public void mapper63_should_keep_the_menu_routine_copied_before_the_bank_switch()
    {
        // Arrange
        var image = AddressCollection();
        new byte[] { 0xA2, 0, 0xBD, 0x40, 0xF1, 0x9D, 0x40, 1, 0xE8, 0xE0, 5, 0xD0, 0xF5, 0xEA }
            .CopyTo(image, 16 + 0x1054);
        new byte[] { 0xA9, 8, 0x85, 0x50, 0x60 }.CopyTo(image, 16 + 0x3140);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[1]);

        // Assert
        var code = game.Trainer.Span;
        var source = code.IndexOf(new byte[] { 0xA9, 8, 0x85, 0x50, 0x60 });
        var read = code.IndexOf(new byte[] { 0xA2, 0, 0xBD });
        Assert.That(source, Is.GreaterThan(0));
        Assert.That(read, Is.GreaterThanOrEqualTo(0));
        Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(code[(read + 3)..]), Is.EqualTo(0x7000 + source));
    }

    [Test]
    public void mapper63_should_read_through_an_embedded_marker_when_the_menu_checks_for_a_following_letter()
    {
        // Arrange
        var image = AddressCollection();
        new byte[] { 0xC8, 0xB1, 0, 0xC9, 0x41, 0xB0, 4, 0x88, 0x4C, 0x80, 0xE2, 0xC9, 0x5B, 0x90, 4 }
            .CopyTo(image, 16 + 0x228D);
        image[16 + 0x1046] = 0x41;
        new byte[] { 0xE6, 0xEA, 0xA9, 3, 0x85, 0x21, 0xEA, 0x44 }.CopyTo(image, 16 + 0x1054);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[1]);

        // Assert
        Assert.That(game.Trainer.Span.IndexOf(new byte[] { 0xE6, 0xEA, 0xA9, 3, 0x85, 0x21 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void mapper63_should_reject_a_truncated_ram_initializer_in_the_second_chip()
    {
        // Arrange
        var image = AddressCollection();
        image[16 + 1048576 + 0x1058] = 0;
        var splitter = new CartridgeSplitter();

        // Act
        Action split = () => splitter.Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper283_should_follow_low_window_pointers_and_keep_a_shared_graphics_service()
    {
        // Arrange
        var image = Image(283, 16, 0);
        var menu = 16 + 7 * 32768 + 0x6000;
        byte[] select = [0xA5, 6, 0x0A, 0xAA, 0xBD, 0x20, 0x71, 0x85, 2, 0xBD, 0x21, 0x71, 0x85, 3, 0x6C, 2, 0];
        select.CopyTo(image, menu + 0x1000);
        new byte[] { 0x24, 0x71, 0x2C, 0x71, 0xA9, 2, 0x8D, 0, 0x80, 0x4C, 0x14, 0xA1,
            0xA9, 3, 0x8D, 0, 0x80, 0x4C, 1, 0x80 }.CopyTo(image, menu + 0x1120);
        new byte[] { 0xA5, 6, 0x18, 0x69, 1, 0xC9, 2, 0xD0, 2, 0xA9, 0, 0x85, 6 }.CopyTo(image, menu + 0x1200);
        new byte[] { 0x4C, 0, 0x73 }.CopyTo(image, menu + 0x903);
        new byte[] { 0x20, 3, 0x69 }.CopyTo(image, 16 + 3 * 32768 + 1);
        byte[] service = [0xCD, 0, 1, 0xD0, 1, 0x60, 0x8D, 0, 1, 0xA9, 0, 0x8D, 1, 0x20,
            0xA9, 5, 0x8D, 0, 0x80, 0xA0, 0, 0x8C, 6, 0x20, 0x8C, 6, 0x20,
            0xA9, 3, 0x8D, 0, 0x80, 0xAD, 0, 1, 0x60];
        service.CopyTo(image, menu + 0x1300);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 12 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xA114, 0x7000 }));
        Assert.That(games[1].MapperNumber, Is.EqualTo(241));
        Assert.That(games[1].ProgramRom.Span[32768], Is.EqualTo(20));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 1, 0x8D, 0, 0x80 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 0, 0x8D, 0, 0x80 }), Is.GreaterThan(0));
    }
}
