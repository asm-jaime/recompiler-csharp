using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class UxromResidentTests : BoardFixture
{
    private const int Fixed = 16 + 7 * 16384;

    [Test]
    public void uxrom_should_keep_only_the_game_in_the_present_chip_when_the_bank_selector_addresses_other_chips()
    {
        // Arrange
        var image = Chip();
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        var game = NromCartridge.FromINes(games[0]);
        Assert.That(game.MapperNumber, Is.EqualTo(2));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(game.ResetVector, Is.EqualTo(0xC080));
        Assert.That(game.NmiVector, Is.EqualTo(0xC200));
        Assert.That(game.VerticalMirroring, Is.True);
        Assert.That(new CartridgeSplitter().Split(games[0]), Is.Empty);
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void uxrom_should_require_a_copied_self_modifying_jump_parallel_selectors_and_live_start_code()
    {
        // Arrange
        var image = Chip();
        var wrongCopy = image.ToArray();
        wrongCopy[Fixed + 0x300A] = 28;
        var wrongPatch = image.ToArray();
        wrongPatch[Fixed + 0x340A] = 0;
        var wrongGroup = image.ToArray();
        wrongGroup[Fixed + 0x3507] = 0x65;
        var noCode = image.ToArray();
        noCode[Fixed + 0x80] = 0;
        var wrongTable = image.ToArray();
        wrongTable[Fixed + 0x340D]++;
        var noCall = image.ToArray();
        noCall[Fixed + 0x3102] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var invalid = new[] { wrongCopy, wrongPatch, wrongGroup, noCode, wrongTable, noCall }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(1));
        Assert.That(invalid.All(selection => selection.Length == 0), Is.True);
    }

    private byte[] Chip()
    {
        var image = Image(2, 8, 0);
        image[6] |= 1;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(image.Length - 4), 0xF000);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(image.Length - 6), 0xC200);
        byte[] copy = [0xA2, 0, 0xBD, 0, 0xF4, 0x9D, 0, 4, 0xE8, 0xE0, 96, 0xD0, 0xF5];
        copy.CopyTo(image, Fixed + 0x3000);
        byte[] call = [0xA5, 9, 0x4C, 0, 4];
        call.CopyTo(image, Fixed + 0x3100);
        byte[] stub = [0x98, 0x48, 0xA5, 9, 0x0A, 0xA8, 0xB9, 0, 0xF3, 0x8D, 29, 4, 0xB9, 1, 0xF3, 0x8D,
            30, 4, 0xA4, 9, 0xB9, 0, 0xF5, 0x8D, 1, 0x60, 0x68, 0xA8, 0x4C, 0, 0];
        stub.CopyTo(image, Fixed + 0x3400);
        for (var index = 0; index < 8; index++)
        {
            image[Fixed + 0x3500 + index] = (byte)(0x40 + index + (index % 2) * 32);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Fixed + 0x3300 + index * 2), 0xC080);
        }
        byte[] game = [0xD8, 0x78, 0xAD, 2, 0x20, 0x10, 0xFB, 0xAD, 2, 0x20, 0x10, 0xFB];
        game.CopyTo(image, Fixed + 0x80);
        return image;
    }
}
