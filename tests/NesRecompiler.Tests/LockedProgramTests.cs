using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class LockedProgramTests : BoardFixture
{
    private const int Source = 16 + 0x1F600;

    private byte[] Collection(int mapper, params ushort[] actions)
    {
        var image = Image(mapper, 32, 0);
        for (var index = 1; index <= 4; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + index * 131072 - 4),
                (ushort)(0xC080 + index));
        }
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 131072 - 4), 0xF600);
        byte[] load = [0xA2, 0, 0xBD, 0, 0xF6, 0x9D, 0, 3, 0xBD, 0, 0xF7, 0x9D, 0, 4, 0xBD, 0,
            0xF8, 0x9D, 0, 5, 0xBD, 0, 0xF9, 0x9D, 0, 6, 0xBD, 0, 0xFA, 0x9D, 0, 7, 0xE8, 0xD0, 0xDF];
        load.CopyTo(image, Source + 0x4E);
        byte[] lookup = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, 0xDC, 3, 0x85, 1, 0xC8, 0xB9, 0xDC, 3, 0x85, 0,
            0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        lookup.CopyTo(image, Source + 0x216);
        byte[] size = [0x0A, 0x0A, 0x18, 0x69, 4, 0xA8, 0xB9, 0x67, 6, 0x95, 0x3B, 0xCA, 0x88, 0xD0, 0xF7];
        size.CopyTo(image, Source + 0x34F);
        image[Source + 0x368] = (byte)(actions.Length - 1);
        image[Source + 0x369] = (byte)actions.Length;
        for (var index = 0; index < actions.Length; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(image.AsSpan(Source + 0xDC + index * 2), actions[index]);
        }
        return image;
    }

    [Test]
    public void t262_should_keep_data_latch_writes_independent_of_program_bytes_after_lock()
    {
        // Arrange
        var image = Collection(265, 0x0380, 0x0388);
        new byte[] { 0x8D, 0, 0xF0, 0x4C, 1, 0xC0, 0, 0,
            0x8D, 0x20, 0xF0, 0x6C, 0xFC, 0xFF }.CopyTo(image, Source + 0x80);
        image[16 + 0x1F000] = 5;

        // Act
        var console = DendyConsole.PowerOn(Games(image)[0]);
        console.Write(0xF000, 6);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(12));
    }

    [Test]
    public void t262_should_wire_cpu_a14_to_program_a14_after_locking_a_pair()
    {
        // Arrange
        var console = Start(265, 32, 0);

        // Act
        console.Write(0xF0A1, 3);
        var initial = Banks(console);
        console.Write(0x8000, 4);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 20, 21, 22, 23 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 24, 25, 26, 27 }));
    }

    [Test]
    public void t262_should_extract_both_halves_of_a_locked_pair()
    {
        // Arrange
        var image = Collection(265, 0x0380, 0x0388);
        new byte[] { 0x8D, 0x20, 0xF0, 0x6C, 0xFC, 0xFF, 0, 0,
            0xA9, 0, 0x8D, 0x81, 0xF0, 0 }.CopyTo(image, Source + 0x80);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0xA711);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xA711));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(games[1].ProgramRom.Span[0], Is.Zero);
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    [Test]
    public void oversized_nrom_should_require_a_complete_t262_dispatcher_in_the_lower_window()
    {
        // Arrange
        var image = Collection(0, 0x0380, 0x0388);
        new byte[] { 0x8D, 0, 0xF0, 0x4C, 0xC0, 0xFE, 0, 0,
            0x8D, 0x20, 0xF0, 0x6C, 0xFC, 0xFF }.CopyTo(image, Source + 0x80);
        var target = 16 + 0x12900;
        image.AsSpan(Source, 1280).CopyTo(image.AsSpan(target));
        image.AsSpan(Source, 1280).Clear();
        for (var page = 0; page < 5; page++)
        {
            image[target + 0x52 + 6 * page] = (byte)(0xA9 + page);
        }
        var truncated = image.ToArray();
        truncated[target + 0x216] = 0;

        // Act
        var games = Games(image);
        var unknown = Games(truncated);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFEC0, 0xC082 }));
        Assert.That(unknown, Is.Empty);
    }

    [Test]
    public void t262_should_select_locked_groups_using_the_big_endian_ram_table_and_its_active_count()
    {
        // Arrange
        var image = Collection(265, 0x0390, 0x0380, 0x0388);
        new byte[] { 0x8D, 0, 0xF0, 0x4C, 1, 0xC0, 0, 0, 0x8D, 0x22, 0xF0, 0x6C, 0xFC, 0xFF,
            0, 0, 0x8D, 0x60, 0xF0, 0x6C, 0xFC, 0xFF }.CopyTo(image, Source + 0x80);
        new byte[] { 3, 0x88 }.CopyTo(image, Source + 0xE2);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 2, 2, 2 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC084, 0xC001, 0xC082 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 48, 0, 16 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
    }

    [Test]
    public void t262_should_resolve_shared_launch_code_relative_to_the_copied_ram_block()
    {
        // Arrange
        var image = Collection(265, 0x0380, 0x038B, 0x039B);
        new byte[] { 0xA9, 0, 0x8D, 0xB8, 1, 0x8D, 0, 0xF0, 0x4C, 1, 0xC0, 0xA9, 0x33, 0x4C, 0x82, 3,
            0xA9, 0, 0x85, 0x18, 0x8D, 0x22, 0xF0, 0x6C, 0xFC, 0xFF, 0xFF, 0xA9, 255, 0x4C, 0x92, 3 }
            .CopyTo(image, Source + 0x80);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0, 0x8D, 0xB8, 1 }));
        Assert.That(games[1].Trainer.Span[1], Is.EqualTo(0x33));
        Assert.That(games[2].Trainer.Span[..4].ToArray(), Is.EqualTo(new byte[] { 0xA9, 255, 0x85, 0x18 }));
    }

    [Test]
    public void t262_should_pair_a_mirrored_program_with_the_pattern_bank_loaded_before_locking()
    {
        // Arrange
        var image = Collection(265, 0x0380, 0x0388);
        new byte[] { 0x8D, 0x20, 0xF0, 0x6C, 0xFC, 0xFF, 0, 0,
            0x20, 0x40, 0xF1, 0xA9, 2, 0x8D, 0x80, 0xF0, 0 }.CopyTo(image, Source + 0x80);
        new byte[] { 0xA9, 5, 0x8D, 0, 0x80, 0xA9, 0xA0, 0x4C, 0, 0xF1 }.CopyTo(image, 16 + 0x1F140);
        new byte[] { 0x85, 1, 0xA0, 0, 0xA9, 0, 0x85, 0, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xAD, 2, 0x20, 0x10, 0xFB, 0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20,
            0xA2, 32, 0xB1, 0, 0x8D, 7, 0x20 }.CopyTo(image, 16 + 0x1F100);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 3 * 16384 - 4), 0xC012);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 2, 0 }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC012));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(11));
    }
}
