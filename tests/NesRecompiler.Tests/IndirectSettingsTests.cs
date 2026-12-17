using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndirectSettingsTests : BoardFixture
{
    private byte[] Menu()
    {
        var image = Image(62, 32, 128);
        new byte[] { 0xA5, 0x34, 0xC9, 1, 0xD0, 30, 0xA5, 0x33, 0xC9, 2, 0xD0, 4, 0xA9, 0, 0x85, 0x33, 0xE6,
            0x33, 0xA9, 0xFF, 0x85, 0x34 }.CopyTo(image, 16 + 0x200);
        new byte[] { 0xA5, 0x33, 0x8D, 0xF0, 1, 0x0A, 0xAA, 0xCA, 0xCA, 0xBD, 0, 0xC0, 0x85, 2, 0xBD, 1, 0xC0,
            0x85, 3, 0xA5, 0x34, 0x8D, 0xF1, 1, 0x0A, 0xA8, 0xB1, 2, 0x85, 0, 0xC8, 0xB1, 2, 0x85, 1,
            0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xD0, 0xF8 }.CopyTo(image, 16 + 0x300);
        new byte[] { 0x10, 0xC0, 0x20, 0xC0 }.CopyTo(image, 16 + 0x4000);
        new byte[] { 0, 0xC1, 16, 0xC1 }.CopyTo(image, 16 + 0x4010);
        new byte[] { 32, 0xC1, 48, 0xC1 }.CopyTo(image, 16 + 0x4020);
        new byte[] { 0xA2, 2, 0x20, 0, 0xC2, 0x8D, 0x16, 0xAB, 0x4C, 0, 0x80 }.CopyTo(image, 16 + 0x4100);
        new byte[] { 0xA2, 7, 0x20, 0, 0xC2, 0x8D, 0x16, 0xAB, 0x4C, 0, 0x80 }.CopyTo(image, 16 + 0x4110);
        new byte[] { 0xA9, 3, 0x8D, 0xA0, 0xFA, 0x9A, 0xA2, 0x70, 0x4C, 0x18, 0xC0 }.CopyTo(image, 16 + 0x4120);
        new byte[] { 0xA9, 0, 0x8D, 0xA0, 0xFA, 0x4C, 0x18, 0xC0 }.CopyTo(image, 16 + 0x4130);
        new byte[] { 0x8E, 0xC4, 1, 0x20, 0x10, 0xC2, 0x60 }.CopyTo(image, 16 + 0x4200);
        new byte[] { 0xAE, 0xF0, 1, 0xAC, 0xF1, 1, 0xA9, 2, 0x60 }.CopyTo(image, 16 + 0x4210);
        return image;
    }

    [Test]
    public void mapper62_should_relocate_nested_calls_and_use_the_written_value_for_the_inner_graphics_page()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 20, 20, 52, 52 }));
        Assert.That(games.Select(game => game.MapperNumber), Is.All.EqualTo(3));
        Assert.That(games[0].Submapper, Is.EqualTo(1));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(192));
        Assert.That(games[1].Trainer.Span[..10].ToArray(), Is.EqualTo(new byte[] { 0xA9, 1, 0x8D, 0xF0, 1, 0xA9, 1, 0x8D, 0xF1, 1 }));
        var subroutine = BinaryPrimitives.ReadUInt16LittleEndian(games[0].Trainer.Span[13..]);
        Assert.That(games[0].Trainer.Span.Slice(subroutine - 0x7000, 3).ToArray(), Is.EqualTo(new byte[] { 0x8E, 0xC4, 1 }));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0x9A, 0xA2, 0x70, 0x4C, 0x18, 0xC0 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper62_should_resolve_a_stale_run_of_helper_links_from_a_matching_ordered_copy_table()
    {
        // Arrange
        var image = ShiftedCalls(0x18, 0x31);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0xA9, 10, 0x60 }), Is.GreaterThan(0));
        Assert.That(games[3].Trainer.Span.IndexOf(new byte[] { 0xA9, 11, 0x60 }), Is.GreaterThan(0));
        Assert.That(image[16 + 0x4610], Is.EqualTo(0x18));
    }

    [Test]
    public void mapper62_should_recover_paired_helper_calls_that_point_past_their_routines()
    {
        // Arrange
        var image = ShiftedCalls(0x24, 0x36);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0xA9, 10, 0x60 }), Is.GreaterThan(0));
        Assert.That(games[3].Trainer.Span.IndexOf(new byte[] { 0xA9, 11, 0x60 }), Is.GreaterThan(0));
        Assert.That(image[16 + 0x4610], Is.EqualTo(0x24));
    }

    private byte[] ShiftedCalls(byte offset, byte stride)
    {
        var image = Menu();
        for (var index = 0; index < 2; index++)
        {
            var helper = (byte)(0x10 + 0x30 * index);
            var stale = (byte)(offset + stride * index);
            new byte[] { 0xA9, 3, 0x8D, 0xB5, 1, 0x20, helper, 0xC4, 0x20, 0x10, 0xC2,
                0x8D, 0x16, 0xAB, 0x4C, 0, 0x80 }.CopyTo(image, 16 + 0x4500 + index * 32);
            new byte[] { 0xA9, 0x80, 0x8D, 0xB5, 1, 0xA9, 1, 0x8D, 0xB6, 1, 0xA9, 2, 0x8D, 0xB7, 1, 0x20, stale, 0xC4,
                0x20, 0x10, 0xC2, 0x8D, 0x16, 0xAB, 0x4C, 0, 0x80 }.CopyTo(image, 16 + 0x4600 + index * 32);
            new byte[] { 0xA0, 0, 0xB9, (byte)(helper + 14), 0xC4, 0x99, 0xB8, 1, 0xC8, 0xC9, 0x60,
                0xD0, 0xF5, 0x60, 0xA9, (byte)(10 + index), 0x60 }.CopyTo(image, 16 + 0x4400 + helper);
        }
        new byte[] { 0, 0xC5, 32, 0xC5 }.CopyTo(image, 16 + 0x4010);
        new byte[] { 0, 0xC6, 32, 0xC6 }.CopyTo(image, 16 + 0x4020);
        return image;
    }
}
