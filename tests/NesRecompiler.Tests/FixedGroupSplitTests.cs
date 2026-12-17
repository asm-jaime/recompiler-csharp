using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FixedGroupSplitTests : BoardFixture
{
    private void Reset(byte[] image, int endBank, ushort address)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + endBank * 16384 - 4), address);
    }

    [Test]
    public void reset_collection_should_pair_each_sixteen_kib_program_with_its_own_character_page()
    {
        // Arrange
        var image = Image(60, 4, 4);
        image[6] |= 1;
        for (var bank = 1; bank <= 4; bank++)
        {
            Reset(image, bank, (ushort)(0xC080 + bank));
        }

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (var index = 0; index < games.Length; index++)
        {
            var card = NromCartridge.FromINes(games[index]);
            Assert.That(card.MapperNumber, Is.Zero);
            Assert.That(card.VerticalMirroring, Is.True);
            Assert.That(card.Read(0x8000), Is.EqualTo(index * 2));
            Assert.That(card.Read(0xC000), Is.EqualTo(index * 2));
            Assert.That(card.CharacterRom.Span[0], Is.EqualTo(index * 8));
            Assert.That(card.ResetVector, Is.EqualTo(0xC081 + index));
        }
    }

    [Test]
    public void reset_collection_should_reject_truncated_sections_and_invalid_entries()
    {
        // Arrange
        var image = Image(60, 4, 4);
        var splitter = new CartridgeSplitter();

        // Act
        Action missing = () => splitter.Split(image[..^1]);
        Action empty = () => splitter.Split(image);

        // Assert
        Assert.That(missing, Throws.TypeOf<InvalidDataException>());
        Assert.That(empty, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void bf9096_should_enter_each_group_at_the_common_fixed_bank_jump()
    {
        // Arrange
        var image = Image(232, 16, 0);
        byte[] select = [0xAD, 0x82, 0x02, 0x8D, 0x88, 0x90, 0x4C, 0x36, 0xC1];
        select.CopyTo(image, 16 + 35);
        for (var group = 0; group < 4; group++)
        {
            Reset(image, (group + 1) * 4, 0xC000);
            var start = 16 + group * 65536 + 49152;
            new byte[] { 0x4C, (byte)group, 0xDF }.CopyTo(image, start + 0x136);
        }

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (var group = 0; group < 4; group++)
        {
            var card = NromCartridge.FromINes(games[group]);
            Assert.That(card.MapperNumber, Is.EqualTo(71));
            Assert.That(card.ProgramRom.Length, Is.EqualTo(65536));
            Assert.That(card.Read(0x8000), Is.EqualTo(group * 8));
            Assert.That(card.ResetVector, Is.EqualTo(0xC136));
            Assert.That(card.Read(0xC137), Is.EqualTo(group));
        }
    }

    [Test]
    public void bf9096_should_follow_indirect_entries_and_swapped_outer_lines()
    {
        // Arrange
        var image = Image(232, 16, 0, 1);
        byte[] dispatch = [0xA9, 0x10, 0x85, 0x31, 0xA9, 0x83, 0x85, 0x32, 0xA9, 0x91, 0x85, 0x33, 0xA9, 0x83, 0x85, 0x34,
            0xAD, 0x12, 0x07, 0x0A, 0xA8, 0xB1, 0x33, 0x85, 0x36, 0xC8, 0xB1, 0x33, 0x85, 0x35, 0xAC, 0x12, 0x07,
            0xB1, 0x31, 0x8D, 0x99, 0x80, 0x6C, 0x35, 0x00];
        dispatch.CopyTo(image, 16 + 28);
        new byte[] { 0, 8, 16, 24 }.CopyTo(image, 16 + 0x310);
        new byte[] { 0xC0, 0x49, 0xC3, 0xF2, 0xC2, 0x45, 0xC1, 0x88 }.CopyTo(image, 16 + 0x391);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games.Select(game => game[16]), Is.EqualTo(new[] { 0, 16, 8, 24 }));
        Assert.That(games.Select(game => NromCartridge.FromINes(game).ResetVector),
            Is.EqualTo(new[] { 0xC049, 0xC3F2, 0xC245, 0xC188 }));
    }

    [Test]
    public void mapper_234_should_split_by_latched_groups_including_a_paired_program()
    {
        // Arrange
        var image = Image(234, 8, 16);
        new byte[] { 0xBD, 0x80, 0xFF, 0x6C, 0xFC, 0xFF }.CopyTo(image, 120);
        new byte[] { 0, 0x42, 0x81, 0 }.CopyTo(image, 16 + 0x7F80);
        Reset(image, 2, 0x8200);
        Reset(image, 4, 0xBC44);
        Reset(image, 6, 0xF111);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        var pair = NromCartridge.FromINes(games[0]);
        var single = NromCartridge.FromINes(games[1]);
        Assert.That(pair.ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(pair.CharacterRom.Length, Is.EqualTo(65536));
        Assert.That(pair.Read(0x8000), Is.EqualTo(8));
        Assert.That(pair.CharacterRom.Span[0], Is.EqualTo(64));
        Assert.That(pair.VerticalMirroring, Is.True);
        Assert.That(single.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(single.Read(0x8000), Is.EqualTo(4));
        Assert.That(single.VerticalMirroring, Is.False);
    }

    [Test]
    public void mapper_234_child_should_switch_inner_banks_on_register_reads_and_leave_peeks_inert()
    {
        // Arrange
        var image = Image(234, 4, 8);
        image[16 + 0x7FE8] = 0x61;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        var peek = console.Peek(0xFFE8);
        var before = Banks(console);

        // Act
        var read = console.Read(0xFFE8);

        // Assert
        Assert.That(peek, Is.EqualTo(0x61));
        Assert.That(before, Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(read, Is.EqualTo(0x61));
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
        Assert.That(Video(console, 0), Is.EqualTo(48));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_234_should_use_menu_records_and_preserve_a_shared_block_entry()
    {
        // Arrange
        var image = Image(234, 8, 16);
        byte[] code = [0xBD, 0x80, 0xFF, 0x6C, 0xFC, 0xFF, 0xBD, 0, 0x85, 0x85, 0xC1, 0xBD, 1, 0x85, 0x85, 0xC0,
            0xA0, 0, 0xB1, 0xC0, 0xAA, 0xCA, 0xF0, 6, 0xCA, 0xF0, 1, 0x60, 0x4C, 0x90, 0x80, 0x60];
        code.CopyTo(image, 16 + 0x80);
        new byte[] { 0, 0x42, 0x81, 0 }.CopyTo(image, 16 + 0x7F80);
        new byte[] { 0x86, 0, 0x86, 8, 0x86, 16, 0, 0 }.CopyTo(image, 16 + 0x500);
        new byte[] { 1, 0, 0, 2, 2, 2 }.CopyTo(image, 16 + 0x600);
        image[16 + 0x608] = 2;
        new byte[] { 1, 0, 0, 1, 1, 1 }.CopyTo(image, 16 + 0x610);
        Reset(image, 2, 0x8200);
        Reset(image, 4, 0xBC44);
        Reset(image, 6, 0xF111);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games.Select(game => NromCartridge.FromINes(game).ResetVector),
            Is.EqualTo(new[] { 0xBC44, 0x809C, 0xF111 }));
    }

    [Test]
    public void mapper_234_should_skip_a_leading_frame_wait_before_interrupts_are_enabled()
    {
        // Arrange
        var image = Image(234, 8, 16);
        byte[] code = [0xBD, 0x80, 0xFF, 0x6C, 0xFC, 0xFF, 0xBD, 0, 0x85, 0x85, 0xC1, 0xBD, 1, 0x85, 0x85, 0xC0,
            0xA0, 0, 0xB1, 0xC0, 0xAA, 0xCA, 0xF0, 6, 0xCA, 0xF0, 1, 0x60, 0x20, 0x35, 0x82, 0x78];
        code.CopyTo(image, 16 + 0x80);
        new byte[] { 0, 0x42, 0x81, 0 }.CopyTo(image, 16 + 0x7F80);
        new byte[] { 0x86, 0, 0x86, 8, 0x86, 16, 0, 0 }.CopyTo(image, 16 + 0x500);
        new byte[] { 1, 0, 0, 2, 2, 2 }.CopyTo(image, 16 + 0x600);
        new byte[] { 0xA5, 0x19, 0xC5, 0x19, 0xF0, 0xFC, 0x60 }.CopyTo(image, 16 + 0x235);
        image[16 + 0x608] = 2;
        new byte[] { 1, 0, 0, 1, 1, 1 }.CopyTo(image, 16 + 0x610);
        Reset(image, 2, 0x8200);
        Reset(image, 4, 0xBC44);
        Reset(image, 6, 0xF111);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games.Select(game => NromCartridge.FromINes(game).ResetVector),
            Is.EqualTo(new[] { 0xBC44, 0x809F, 0xF111 }));
    }

    [Test]
    public void bf9096_should_infer_swapped_lines_when_only_that_order_follows_the_reset_stubs()
    {
        // Arrange
        var image = Image(232, 16, 0);
        byte[] dispatch = [0xA9, 0x10, 0x85, 0x31, 0xA9, 0x83, 0x85, 0x32, 0xA9, 0x91, 0x85, 0x33, 0xA9, 0x83, 0x85, 0x34,
            0xAD, 0x12, 0x07, 0x0A, 0xA8, 0xB1, 0x33, 0x85, 0x36, 0xC8, 0xB1, 0x33, 0x85, 0x35, 0xAC, 0x12, 0x07,
            0xB1, 0x31, 0x8D, 0x99, 0x80, 0x6C, 0x35, 0x00];
        dispatch.CopyTo(image, 16 + 28);
        new byte[] { 0, 8, 16, 24 }.CopyTo(image, 16 + 0x310);
        new byte[] { 0xC0, 0x49, 0xC3, 0xF2, 0xC2, 0x45, 0xC1, 0x88 }.CopyTo(image, 16 + 0x391);

        byte[] stub = [0xA9, 0, 0x8D, 0, 0x90, 0x6C, 0xFC, 0xFF];
        stub.CopyTo(image, 16 + 65536 + 0xC245 - stub.Length);
        stub.CopyTo(image, 16 + 2 * 65536 + 0xC3F2 - stub.Length);
        stub.CopyTo(image, 16 + 3 * 65536 + 0xC188 - stub.Length);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games.Select(game => game[16]), Is.EqualTo(new[] { 0, 16, 8, 24 }));
        Assert.That(games.Select(game => NromCartridge.FromINes(game).ResetVector),
            Is.EqualTo(new[] { 0xC049, 0xC3F2, 0xC245, 0xC188 }));
    }
}
