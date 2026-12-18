using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3ChoiceTests : BoardFixture
{
    private const int Fixed = 16 + 7 * 16384;

    [Test]
    public void mmc3_choice_should_bypass_the_cursor_and_preserve_only_the_selected_module()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (var index = 0; index < games.Length; index++)
        {
            var game = games[index];
            Assert.That(game.MapperNumber, Is.EqualTo(4));
            Assert.That(game.ResetVector, Is.EqualTo(0xE050));
            Assert.That(game.ProgramRom.Span.Slice(7 * 16384 + 0x2C00, 5).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, (byte)index, 0x85, 1, 0x60 }));
            Assert.That(game.ProgramRom.Span[10 * 8192], Is.EqualTo(10));
            Assert.That(game.ProgramRom.Span[2 * 8192], Is.EqualTo(2));
            Assert.That(game.CharacterRom.Length, Is.EqualTo(131072));
            for (var module = 1; module < 4; module++)
            {
                var bank = 2 + module * 2;
                var actual = game.ProgramRom.Span.Slice(bank * 8192, 16384);
                if (module == index)
                {
                    Assert.That(actual.SequenceEqual(image.AsSpan(16 + bank * 8192, 16384)), Is.True);
                }
                else
                {
                    Assert.That(actual.IndexOfAnyExcept((byte)0), Is.EqualTo(-1));
                }
            }
        }
    }

    [Test]
    public void mmc3_choice_should_leave_a_single_game_or_unmatched_module_directory_alone()
    {
        // Arrange
        var image = Menu();
        var unrelated = Image(4, 8, 16);
        var repeated = image.ToArray();
        repeated[Fixed + 0x29] = 6;
        var wrongCursor = image.ToArray();
        wrongCursor[Fixed + 0x2804] = 4;
        var missing = image.ToArray();
        missing[16 + 6 * 8192] = 0;

        // Act
        var games = Games(image);
        var rejected = new[] { unrelated, repeated, wrongCursor, missing }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    private byte[] Menu()
    {
        var image = Image(4, 8, 16);
        byte[] dispatch = [0xAD, 1, 0, 0xC9, 1, 0xF0, 8, 0xC9, 2, 0xF0, 15, 0xC9, 3, 0xF0, 22,
            0xA9, 4, 0x8D, 0, 0, 0x20, 0x54, 0xC4, 0x4C, 0x30, 0xC0,
            0xA9, 6, 0x8D, 0, 0, 0x20, 0x5B, 0xC4, 0x4C, 0x30, 0xC0,
            0xA9, 8, 0x8D, 0, 0, 0x20, 0x18, 0xC5];
        dispatch.CopyTo(image, Fixed + 3);
        byte[] choose = [0x20, 0, 0xEC, 0xAD, 1, 0, 0xD0, 0x13, 0xA9, 0x88, 0x8D, 0x85, 3, 0x8D, 0, 0x20,
            0xA9, 1, 0x8D, 0x9C, 3, 0x20, 0xB0, 0xEE, 0x4C, 0, 0xE8, 0x4C, 3, 0xC0];
        choose.CopyTo(image, Fixed + 0x2800);
        byte[] menu = [0xA9, 0, 0x8D, 0x9B, 5, 0x20, 0x2B, 0xE6, 0x20, 0, 0x80, 0x60];
        menu.CopyTo(image, Fixed + 0x2C00);
        for (var bank = 4; bank <= 8; bank += 2)
        {
            new byte[] { 0x4C, 0x10, 0x80, 0x4C, 0x50, 0x85 }.CopyTo(image, 16 + bank * 8192);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 16380), 0xE050);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
