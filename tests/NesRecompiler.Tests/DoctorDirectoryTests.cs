using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class DoctorDirectoryTests : BoardFixture
{
    private const int Directory = 16 + 0x44;
    private const int Origin = 16 + 512;
    private const int Bank = 16384;

    [Test]
    public void doctor_directory_should_follow_trainer_offsets_instead_of_the_rounded_header_boundary()
    {
        // Arrange
        var image = Collection();
        var original = image.ToArray();
        var exact = image.ToArray();
        exact[4] = 12;
        exact[5] = 4;

        // Act
        var games = new CartridgeSplitter().Split(image);
        var aligned = new CartridgeSplitter().Split(exact);
        var cards = games.Select(data => NromCartridge.FromINes(data)).ToArray();

        // Assert
        Assert.That(cards, Has.Length.EqualTo(4));
        Assert.That(cards.Select(card => card.MapperNumber), Is.EqualTo(new[] { 0, 0, 3, 2 }));
        Assert.That(cards.Select(card => card.ProgramRom.Length / Bank), Is.EqualTo(new[] { 1, 1, 2, 8 }));
        Assert.That(cards.Select(card => card.CharacterRom.Length / 8192), Is.EqualTo(new[] { 1, 1, 2, 0 }));
        Assert.That(cards.Select(card => card.ProgramRom.Span[0]), Is.EqualTo(new[] { 20, 21, 22, 24 }));
        Assert.That(cards.Select(card => card.ResetVector), Is.EqualTo(new[] { 0xC100, 0xC200, 0x8100, 0xC300 }));
        Assert.That(cards.Take(3).Select(card => card.CharacterRom.Span[0]), Is.EqualTo(new[] { 60, 61, 62 }));
        Assert.That(cards[2].CharacterRom.Span[8192], Is.EqualTo(63));
        Assert.That(cards.All(card => card.Trainer.IsEmpty), Is.True);
        Assert.That(aligned, Is.EqualTo(games));
        Assert.That(image, Is.EqualTo(original));
    }

    [Test]
    public void doctor_directory_should_reject_unrelated_trainers_and_broken_program_or_graphics_chains()
    {
        // Arrange
        var image = Collection();
        var badOffset = image.ToArray();
        badOffset[Directory + 10]++;
        var overlap = image.ToArray();
        overlap[Directory + 11]--;
        var badCount = image.ToArray();
        badCount[16] = 4;
        var badEntry = image.ToArray();
        badEntry[Origin + 2 * Bank - 3] = 0;
        var noDirectory = image.ToArray();
        noDirectory.AsSpan(16, 512).Clear();
        var truncated = image[..^8192];

        // Act
        var games = new CartridgeSplitter().Split(image);
        var rejected = new[] { badOffset, overlap, badCount, badEntry, noDirectory, truncated }
            .Select(candidate => new CartridgeSplitter().Split(candidate)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(rejected.All(selection => selection.Length == 0), Is.True);
    }

    private byte[] Collection()
    {
        var image = new byte[Origin + 14 * Bank];
        Image(6, 11, 6).AsSpan(0, 16).CopyTo(image);
        image[6] |= 4;
        image[16] = 3;
        image[17] = 0xE0;
        image.AsSpan(16 + 4, 192).Fill(0xFF);
        byte[] ids = [0x10, 1, 0x10, 9, 0x11, 25, 0x20, 28];
        ids.CopyTo(image, 20);
        byte[] table = [1, 0, 31, 0, 0, 0, 0, 1, 0x10, 1, 1, 2, 0x80, 0xE0, 3, 4];
        table.CopyTo(image, Directory);
        for (var index = 0; index < 12; index++)
        {
            image[Origin + index * Bank] = (byte)(20 + index);
        }
        for (var index = 0; index < 4; index++)
        {
            image[Origin + 12 * Bank + 8192 * index] = (byte)(60 + index);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Origin + Bank - 4), 0xC100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Origin + 2 * Bank - 4), 0xC200);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Origin + 4 * Bank - 4), 0x8100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Origin + 12 * Bank - 4), 0xC300);
        return image;
    }
}
