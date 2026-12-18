using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mapper126MenuTests : BoardFixture
{
    [Test]
    public void mapper126_should_keep_the_inner_graphics_register_when_the_game_writes_it_after_lock()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA9, 3, 0x8D, 2, 0x60, 0x60 }.CopyTo(image, 16 + 4 * 8192 + 0x490);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[1]);

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(126));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(game.CharacterRom.Span[2 * 8192], Is.EqualTo(16));
        Assert.That(game.CharacterRom.Span[3 * 8192], Is.EqualTo(24));
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.Trainer.Span[..18].ToArray(), Is.EqualTo(new byte[]
        {
            0xA9, 2, 0x8D, 2, 0x60, 0xA9, 0x93, 0x8D, 3, 0x60, 0xA9, 1, 0x8D, 0, 0xA0, 0x4C, 0x90, 0x84
        }));
    }

    [Test]
    public void mapper126_should_resolve_paged_choices_and_copy_each_locked_bank_with_its_launch_settings()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0, 0 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768, 16384 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 18, 4, 18 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 24, 16, 24 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x8490, 0x7000 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
        Assert.That(games[0].Trainer.Span[..11].ToArray(), Is.EqualTo(new byte[]
            { 0xA9, 6, 0x8D, 0xF3, 4, 0xAD, 0xF3, 4, 0x8D, 0xFF, 7 }));
        Assert.That(games[0].Trainer.Span[11..14].ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x90, 0x80 }));
        Assert.That(games[2].Trainer.Span[1], Is.EqualTo(1));
    }

    [Test]
    public void mapper126_should_require_a_complete_lookup_and_real_bank_register_service()
    {
        // Arrange
        var broken = Menu();
        var wrong = Menu();
        broken[16 + 0x3E300] = 0xFF;
        wrong[16 + 0x3E101] = 7;

        // Act
        var invalid = new CartridgeSplitter().Split(broken);
        var unrelated = new CartridgeSplitter().Split(wrong);

        // Assert
        Assert.That(invalid, Is.Empty);
        Assert.That(unrelated, Is.Empty);
    }

    private byte[] Menu()
    {
        var image = Image(126, 128, 128);
        var start = 16 + 0x3E000;
        byte[] select = [0xA5, 0x70, 0xC9, 2, 0x90, 5, 0x38, 0xE9, 2, 0xD0, 0xF7,
            0x0A, 0xAA, 0xBD, 0, 0xE2, 0x85, 0, 0xBD, 1, 0xE2, 0x85, 1, 0xA5, 0x71, 0x0A, 0x0A, 0xA8,
            0xB1, 0, 0x8D, 0xF2, 4, 0xC8, 0xB1, 0, 0x8D, 0xF0, 4, 0xC8, 0xB1, 0, 0x8D, 0xF1, 4,
            0xC8, 0xB1, 0, 0x8D, 0xF3, 4, 0xAD, 0, 0xE3, 0x85, 2, 0xAD, 1, 0xE3, 0x85, 3, 0xAD,
            0xF0, 4, 0x0A, 0xA8, 0xB1, 2, 0x85, 4, 0xC8, 0xB1, 2, 0x85, 5, 0xA0, 0, 0xB1, 4,
            0x99, 0, 4, 0xC8, 0xC0, 0xD0, 0xD0, 0xF6];
        select.CopyTo(image, start + 16);
        new byte[] { 0xA2, 6, 0x8E, 0, 0x80, 0x8D, 1, 0x80, 0xE8, 0x8E, 0, 0x80,
            9, 1, 0x8D, 1, 0x80, 0x60 }.CopyTo(image, start + 0x100);
        new byte[] { 0x10, 0xE2, 0x19, 0xE2 }.CopyTo(image, start + 0x200);
        new byte[] { 0, 2, 0, 6, 0, 1, 0, 0, 0xFF, 0, 2, 0, 1, 0, 1, 0, 0, 0xFF }.CopyTo(image, start + 0x210);
        new byte[] { 2, 0xE3, 0x24, 0xE3, 8, 0xE3, 0x24, 0xE3 }.CopyTo(image, start + 0x300);
        byte[] first = [0xA9, 1, 0x8D, 0, 0xA0, 0xA9, 4, 0x20, 0, 0xE1,
            0xA9, 0xE0, 0x8D, 0, 0x60, 0xA9, 2, 0x8D, 2, 0x60, 0xA9, 0x93, 0x8D, 3, 0x60, 0x4C, 0x90, 0x84];
        first.CopyTo(image, start + 0x308);
        byte[] second = [0xAD, 0xF3, 4, 0x8D, 0xFF, 7, 0xA9, 0, 0x8D, 0, 0xA0, 0xA9, 2, 0x20, 0, 0xE1,
            0xA9, 0xE1, 0x8D, 0, 0x60, 0xA9, 3, 0x8D, 2, 0x60, 0xA9, 0x91, 0x8D, 3, 0x60, 0x6C, 0xFC, 0xFF];
        second.CopyTo(image, start + 0x324);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 20 * 8192 - 4), 0x8090);
        return image;
    }
}
