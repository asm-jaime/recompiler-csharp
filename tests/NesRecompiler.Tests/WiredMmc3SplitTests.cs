using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class WiredMmc3SplitTests : BoardFixture
{
    [Test]
    public void mapper_215_should_keep_the_first_game_and_visit_only_reachable_wiring_choices()
    {
        // Arrange
        var image = Collection(2);
        byte[] handlers = [0xA9, 0, 0x8D, 1, 0x50, 0xA9, 3, 0x8D, 7, 0x50, 0x6C, 0xFC, 0xFF,
            0xA5, 0x21, 0xC9, 2, 0xF0, 0x12, .. SmallGroup(0), .. SmallGroup(0x30)];
        handlers.CopyTo(image, 16 + 0x68209);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].MapperNumber, Is.EqualTo(215));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(32));
        Assert.That(games[0].ProgramRom.Span[0x28100], Is.EqualTo(0x60));
        Assert.That(image[16 + 0x68100], Is.EqualTo(0x20));
        Assert.That(games[1].MapperNumber, Is.EqualTo(215));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(262144));
        Assert.That(games[1].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 3, 0x8D, 7, 0x50, 0x4C, 0x12, 0xEA }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0x7000));
    }

    [Test]
    public void mapper_215_should_follow_counted_branches_to_the_two_smaller_program_and_pattern_groups()
    {
        // Arrange
        var image = Collection(3);
        byte[] handlers = [0xA5, 0x21, 0xC9, 2, 0xF0, 0x12, .. SmallGroup(0), .. SmallGroup(0x30)];
        handlers.CopyTo(image, 16 + 0x68209);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games[1].MapperNumber, Is.EqualTo(4));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xD540));
        Assert.That(games[1].CharacterRom.Length, Is.EqualTo(131072));
        Assert.That(games[2].ProgramRom.Span[0], Is.EqualTo(16));
        Assert.That(games[2].CharacterRom.Span[0], Is.EqualTo(128));
        Assert.That(games[2].ResetVector, Is.EqualTo(0xEA12));
    }

    [Test]
    public void mapper_215_should_ignore_an_unused_switch_without_a_cursor_and_return_path()
    {
        // Arrange
        var image = Image(215, 32, 64);
        byte[] code = [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, .. SmallGroup(0), .. SmallGroup(0x30)];
        code.CopyTo(image, 16 + 0x50000);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    private byte[] Collection(byte count)
    {
        var image = Image(215, 32, 64);
        Word(image, 131072 - 4, 0xD540);
        Word(image, 262144 - 4, 0xEA12);
        Word(image, 524288 - 4, 0xE380);
        byte[] loop = [0x20, 0, 0x86, 0xAD, 2, 3, 0x18, 0x65, 1, 0xC9, 0x20];
        byte[] choose = [0xE6, 0x21, 0xA5, 0x21, 0xC9, count, 0x90, 4, 0xA9, 0, 0x85, 0x21, 0x4C, 0, 0x81,
            0xA5, 6, 0x29, 0xD0, 0xF0, 0xF7, 0xA5, 0x21, 0xF0, 0x0E, 0xA2, 0, 0xBD, 0, 0x82, 0x9D, 0, 6,
            0xE8, 0xD0, 0xF7, 0x4C, 0, 6, 0x60];
        byte[] transfer = [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20];
        loop.CopyTo(image, 16 + 0x68100);
        choose.CopyTo(image, 16 + 0x68150);
        transfer.CopyTo(image, 16 + 0x68200);
        return image;
    }

    private byte[] SmallGroup(byte bank) => [0xA9, 0x40, 0x8D, 0, 0x50, 0xA9, bank, 0x8D, 1, 0x50,
        0xA9, 0, 0x8D, 7, 0x50, 0x6C, 0xFC, 0xFF];

    private void Word(byte[] image, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + offset), (ushort)value);

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
}
