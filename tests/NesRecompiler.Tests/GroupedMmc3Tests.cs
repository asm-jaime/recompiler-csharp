using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class GroupedMmc3Tests : BoardFixture
{
    [Test]
    public void mapper_44_should_use_both_final_blocks_for_either_high_selector()
    {
        // Arrange
        var image = Image(44, 64, 128);
        image[16 + 1048576 + 0x3FF * 1024] = 77;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        console.Write(0x8000, 2);
        console.Write(0x8001, 0xFF);

        // Act
        console.Write(0xA001, 6);
        var before = Banks(console);
        var pattern = Video(console, 0x1000);
        console.Write(0xA003, 7);

        // Assert
        Assert.That(before, Is.EqualTo(new[] { 96, 97, 126, 127 }));
        Assert.That(Banks(console), Is.EqualTo(before));
        Assert.That(pattern, Is.EqualTo(77));
    }

    [Test]
    public void mapper_44_should_use_rollover_count_and_direct_entry_for_block_zero()
    {
        // Arrange
        var image = Image(44, 64, 128);
        for (var index = 1; index <= 6; index++)
        {
            var end = (index + 1) * 131072;
            if (index == 6)
            {
                end = 1048576;
            }
            Word(image, end - 4, 0xD500 + index);
        }
        byte[] selector = [0xA5, 7, 0x18, 0x69, 1, 0xC9, 7, 0xD0, 2, 0xA9, 0, 0x85, 7, 0x60,
            0xA2, 0, 0xBD, 0x1C, 0x82, 0x9D, 0, 3, 0xE8, 0xD0, 0xF7, 0x4C, 0, 3,
            0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA5, 7, 0x8D, 1, 0xA0, 0xF0, 3,
            0x6C, 0xFC, 0xFF, 0x4C, 0x0E, 0xEC];
        selector.CopyTo(image, 16 + 0x200);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(7));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xEC0E));
        Assert.That(games[4].ResetVector, Is.EqualTo(0xD504));
        Assert.That(games[5].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[6].ProgramRom.Length, Is.EqualTo(262144));
        Assert.That(games[6].CharacterRom.Length, Is.EqualTo(262144));
        Assert.That(games[6].ProgramRom.Span[0], Is.EqualTo(96));
    }

    [Test]
    public void mapper_44_should_route_a_four_way_state_table_past_the_selector_only_in_the_first_game()
    {
        // Arrange
        var image = Image(44, 32, 64);
        for (var index = 1; index <= 4; index++)
        {
            Word(image, index * 131072 - 4, 0xC080 + index);
        }
        byte[] states = [0xA5, 5, 0x20, 0, 0xC5, 0, 0x81, 0, 0x82, 0, 0x83, 0, 0x84, 0, 0x85,
            0, 0x86, 0, 0x87, 0, 0x88, 0, 0x89, 0x32, 0x87];
        byte[] choices = [0xAD, 0xE0, 4, 0x49, 2, 0x4C, 0x14, 0x87, 0xAD, 0xE0, 4, 0x49, 1];
        byte[] copy = [0xAD, 0xE0, 4, 0xD0, 3, 0xE6, 5, 0x60, 0xA9, 8, 0x85, 5, 0x60,
            0xA2, 0, 0xBD, 0, 0x8A, 0x9D, 0, 6, 0xE8, 0xE0, 36, 0x90, 0xF5];
        byte[] switcher = [0xA9, 0xFF, 0xEA, 0xEA, 0xEA, 0xAE, 0xE0, 4, 0xBD, 0x24, 0x8A, 0x8E, 1, 0xA0,
            0xA9, 0, 0xEA, 0xEA, 0xEA, 0xA9, 0x80, 0xEA, 0xEA, 0xEA, 0xE0, 3, 0xD0, 5,
            0xA9, 0, 0x8D, 0, 0xA0, 0x6C, 0xFC, 0xFF];
        states.CopyTo(image, 16 + 0x20);
        choices.CopyTo(image, 16 + 0x704);
        copy.CopyTo(image, 16 + 0x725);
        switcher.CopyTo(image, 16 + 0xA00);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(4));
        Assert.That(games[0].ProgramRom.Span[0x2E], Is.EqualTo(0x88));
        Assert.That(image[16 + 0x2E], Is.EqualTo(0x85));
        Assert.That(games[3].ResetVector, Is.EqualTo(0xC084));
    }

    [Test]
    public void mapper_37_should_apply_the_inline_bank_pair_to_both_low_program_groups()
    {
        // Arrange
        var image = Image(37, 16, 32);
        Word(image, 131072 - 4, 0x8000);
        Word(image, 262144 - 4, 0xE455);
        byte[] pair = [0xA9, 6, 0x8D, 0, 0x80, 0xA9, 4, 0x8D, 1, 0x80,
            0xA9, 7, 0x8D, 0, 0x80, 0xA9, 5, 0x8D, 1, 0x80];
        byte[] loader = [0xA0, 0, 0xB9, 0x33, 0xC1, 0xC9, 0xEA, 0xF0, 7, 0x99, 0, 4, 0xC8,
            0x4C, 2, 0xC1, 0xBD, 0x19, 0xC1, 0x8D, 1, 4, 0x4C, 0, 4, 3, 2, 4, .. pair,
            0x4C, 0x32, 0x81, 0xA9, 0, 0x8D, 0, 0x60, 0xA9, 0x80, 0x8D, 1, 0xA0, 0x6C, 0xFC, 0xFF, 0xEA];
        byte[] dispatch = [0xA5, 0x22, 0xC9, 1, 0xD0, 3, 0x4C, 0x1C, 0xC1, .. pair];
        dispatch.CopyTo(image, 16 + 0xC020);
        loader.CopyTo(image, 16 + 0xC100);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 0, 16 }));
        Assert.That(games[0].Trainer.Span[..23].ToArray(), Is.EqualTo((byte[])[.. pair, 0x4C, 0, 0x80]));
        Assert.That(games[1].Trainer.Span[..23].ToArray(), Is.EqualTo((byte[])[.. pair, 0x4C, 0x32, 0x81]));
        Assert.That(games[2].ResetVector, Is.EqualTo(0xE455));
        Assert.That(games[2].CharacterRom.Span[0], Is.EqualTo(128));
    }

    [Test]
    public void mapper_47_should_follow_cross_bank_returns_and_disable_reentry_to_the_selector()
    {
        // Arrange
        var image = Image(47, 16, 32);
        for (var source = 0; source < 2; source++)
        {
            byte[] routine = [0xA2, 1, 0x4C, 7, 0xEA, 0xA2, 0, 0xA9, (byte)(0xE0 + source), 0x48,
                0xA9, 0x64, 0x48, 0x86, 0x1D, 0x20, 0x15, 0xEA, 0x4C, 0, 5,
                0xA2, 0, 0xBD, 0x23, 0xEA, 0x9D, 0, 5, 0xE8, 0xE0, 0x21, 0x90, 0xF5, 0x60,
                0xA9, 0x80, 0x8D, 1, 0xA0, 0xA5, 0x1D, 0x8D, 0, 0x60];
            routine.CopyTo(image, 16 + source * 131072 + 0x1EA00);
        }
        byte[] condition = [0xAD, 0xE0, 0xFF, 0x29, 4, 0xF0, 11, 0x20, 0, 0xF2, 0xAD, 0, 3, 0xD0, 3, 0x4C, 5, 0xEA];
        condition.CopyTo(image, 16 + 0x3E200);
        image[16 + 0x3FFE0] = 7;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE165));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xE065));
        Assert.That(games[1].ProgramRom.Span[^32], Is.EqualTo(3));
        Assert.That(image[16 + 0x3FFE0], Is.EqualTo(7));
    }

    [Test]
    public void mapper_47_should_take_both_entry_points_from_the_copied_high_bit_handlers()
    {
        // Arrange
        var image = Image(47, 16, 64);
        byte[] selector = [0xA9, 0xC0, 0x8D, 0, 0x60, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 1, 0x20,
            0x8D, 0, 0x20, 0xA9, 0xC0, 0x8D, 0, 0x60, 0xEA, 0xEA, 0xEA, 0x4C, 0x13, 0xFA,
            0xA9, 0x80, 0x8D, 0, 0x60, 0xEA, 0xEA, 0x4C, 8, 0xE1];
        selector.CopyTo(image, 16 + 0x18340);
        Word(image, 0x18400, 0x8340);
        Word(image, 0x18402, 0x835B);
        image[16 + 262144 + 262144] = 78;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xFA13));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xE108));
        Assert.That(games[1].CharacterRom.Length, Is.EqualTo(262144));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(78));
    }

    [Test]
    public void grouped_board_should_leave_single_images_without_launch_code_alone()
    {
        // Arrange
        var images = new[] { Image(37, 16, 32), Image(44, 16, 32), Image(47, 16, 32) };

        // Act
        var results = images.Select(image => new CartridgeSplitter().Split(image));

        // Assert
        Assert.That(results, Is.All.Empty);
    }

    private void Word(byte[] image, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + offset), (ushort)value);

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
}
