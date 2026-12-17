using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Bf9096StartupTests : BoardFixture
{
    private byte[] Groups()
    {
        var image = Image(232, 16, 0);
        for (var group = 0; group < 4; group++)
        {
            var bank = image.AsSpan(16 + group * 65536, 65536);
            BinaryPrimitives.WriteUInt16LittleEndian(bank[^4..], 0xC190);
            new byte[] { 0x78, 0xD8, 0xA2, 0xFF, 0x9A }.CopyTo(bank[0xC190..]);
            new byte[] { 0x4C, 0x80, 0xC6 }.CopyTo(bank[0xC055..]);
        }
        return image;
    }

    [Test]
    public void common_entry_should_preserve_the_menu_store_pair_before_jumping_into_the_game()
    {
        // Arrange
        var image = Groups();
        byte[] setup = [0xA2, 0x43, 0x8E, 0x4C, 7, 0x8E, 0x4B, 7];
        setup.CopyTo(image, 160);
        new byte[] { 0xAD, 0x4A, 7, 0x8D, 0, 0x90, 0x4C, 0x55, 0xC0 }.CopyTo(image, 160 + setup.Length);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        foreach (var game in games)
        {
            var card = NromCartridge.FromINes(game);
            Assert.That(card.ResetVector, Is.EqualTo(0xC190));
            Assert.That(card.ProgramRom.Span.Slice(0xC195, setup.Length).ToArray(), Is.EqualTo(setup));
            Assert.That(card.ProgramRom.Span.Slice(0xC19D, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x55, 0xC0 }));
        }
        Assert.That(image[16 + 0xC195], Is.Zero);
    }

    [Test]
    public void indirect_entry_should_keep_both_immediate_stores_and_the_selected_target()
    {
        // Arrange
        var image = Groups();
        byte[] setup = [0xA9, 0x84, 0x8D, 0x31, 7, 0xA9, 0x19, 0x8D, 0x32, 7];
        byte[] code = [0xA9, 0x80, 0x85, 0x21, 0xA9, 0x84, 0x85, 0x22, 0xA9, 0xA0, 0x85, 0x23, 0xA9, 0x84, 0x85, 0x24,
            .. setup, 0xAD, 0x40, 7, 0x8D, 0x30, 7, 0xAD, 0x30, 7, 0x0A, 0xA8, 0xB1, 0x23, 0x85, 0x26, 0xC8, 0xB1, 0x23,
            0x85, 0x25, 0xAC, 0x30, 7, 0xB1, 0x21, 0x8D, 0, 0x80, 0x6C, 0x25, 0];
        code.CopyTo(image, 48);
        new byte[] { 0, 8, 16, 24 }.CopyTo(image, 16 + 0x480);
        new byte[] { 0xC5, 0, 0xC6, 0, 0xC7, 0, 0xC8, 0 }.CopyTo(image, 16 + 0x4A0);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        for (var slot = 0; slot < 4; slot++)
        {
            var card = NromCartridge.FromINes(games[slot]);
            Assert.That(card.ResetVector, Is.EqualTo(0xC190));
            Assert.That(card.ProgramRom.Span.Slice(0xC195, setup.Length).ToArray(), Is.EqualTo(setup));
            Assert.That(card.ProgramRom.Span.Slice(0xC19F, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, (byte)(0xC5 + slot) }));
        }
    }
}
