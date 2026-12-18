using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class LaunchTableTests : BoardFixture
{
    private byte[] Menu(int mapper, int page, byte[] records)
    {
        var image = Image(mapper, 8, 8);
        int start = 16 + page * 16384;
        byte[] table = [0xA2, 3, 6, 0xC9, 0x26, 0xCA, 0xCA, 0xD0, 0xF9, 0x18, 0xA5, 0xC9, 0x69, 0x40, 0x85, 0,
            0xA5, 0xCA, 0x69, 0xD2, 0x85, 1, 0xA0, 0, 0xA9, 0xA9, 0x8D, 0, 4];
        table.CopyTo(image, start + 0x130);
        byte[] build = [0xA9, 0x8D, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4, 0xC8, 0xE8,
            0xE8, 0xE8, 0xEA, 0xEA, 0xA9, 0x4C, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4];
        build.CopyTo(image, start + 0x974);
        records.CopyTo(image, start + 0x1248);
        byte[] choices = [0, 2, 0, 2, 4, 3, 7, 1, 0, 1, 0, 1, 5, 4, 1, 2, 0, 4, 0, 4, 9, 5, 2, 3,
            2, 3, 0, 3, 4, 1, 2, 4];
        choices.CopyTo(image, start + 0x2240);
        for (var bank = 0; bank < 8; bank++)
        {
            image.AsSpan(16 + bank * 16384 + 32, 64).Fill(0x78);
        }
        return image;
    }

    [Test]
    public void realtec_launch_table_under_a_sachen_header_should_use_address_bits_for_both_roms()
    {
        // Arrange
        var image = Menu(133, 0, [0, 0, 0, 0xF0, 0, 0xC0, 0x20, 1, 0, 0, 0, 0xF2, 10, 0xC0, 0x21, 2,
            0, 0, 0, 0xF0, 19, 0x80, 0x22, 3, 0, 0, 0, 0xF0, 28, 0x80, 0x30, 4]);
        var unrelated = image.ToArray();
        unrelated[16 + 0x974] = 0;

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
        var ordinary = new CartridgeSplitter().Split(unrelated);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC020, 0xC021, 0x8022, 0x8030 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 4, 8, 12 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 16, 24, 32 }));
        Assert.That(ordinary, Is.Empty);
    }

    [Test]
    public void d1038_should_use_only_selected_records_with_mixed_program_windows_and_separate_graphics()
    {
        // Arrange
        var image = Menu(59, 1, [7, 0xFF, 0, 0xF2, 0x67, 0x80, 0x20, 1, 0, 0, 0, 0xF2, 0xC5, 0xC0, 0x21, 2,
            0, 0, 0, 0xF2, 0x99, 0xC0, 0x22, 3, 0, 0, 0, 0xF2, 0xC5, 0xC0, 0x21, 4, 0, 0, 0, 0xF2, 0x84, 0xC0, 0x30, 5]);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8020, 0xC021, 0xC022 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384, 16384 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 12, 8, 2 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 56, 40, 8 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, true, false }));
    }

    [Test]
    public void realtec_should_apply_the_graphics_latch_in_each_preparation_routine()
    {
        // Arrange
        var image = Menu(236, 7, [0xD8, 0x10, 0, 0xF0, 0x20, 0x80, 0x20, 1, 0xD8, 0x20, 0, 0xF0, 0x34, 0xC0, 0x21, 2,
            0xD8, 0x30, 0, 0xF0, 0x37, 0xC0, 0x22, 3, 0xD8, 0x30, 0, 0xF0, 0x37, 0xC0, 0x22, 4]);
        var start = 16 + 7 * 16384;
        new byte[] { 0x85, 0x1A, 0x8D, 0x20, 0xA0, 0x60 }.CopyTo(image, start + 0x1810);
        new byte[] { 0x20, 0x30, 0xCC, 0xA9, 3, 0x8D, 3, 0xA0, 0x60 }.CopyTo(image, start + 0x1820);
        new byte[] { 0x85, 0x1A, 0xA9, 0x27, 0x8D, 0x26, 0xA0, 0x60 }.CopyTo(image, start + 0x1830);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 0, 24, 48 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true, false }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 0, 8, 14 }));
    }

    [Test]
    public void realtec_launch_code_under_a_data_latch_header_should_recover_address_wiring_and_reset_entries()
    {
        // Arrange
        var image = Menu(57, 7, [0xD8, 0x10, 0, 0xF0, 0x37, 0xC0, 0x22, 1, 0xD8, 0x20, 0, 0xF0, 0x30, 0, 0, 2,
            0xD8, 0x30, 0, 0xF0, 0x31, 0, 0, 3, 0xD8, 0x30, 0, 0xF0, 0x31, 0, 0, 4]);
        var start = 16 + 7 * 16384;
        new byte[] { 0x8D, 7, 0xA0, 0x60 }.CopyTo(image, start + 0x1810);
        new byte[] { 0x8D, 0x20, 0xA0, 0x60 }.CopyTo(image, start + 0x1820);
        new byte[] { 0x8D, 1, 0xA0, 0x60 }.CopyTo(image, start + 0x1830);
        new byte[] { 0x20, 0xC0 }.CopyTo(image, 16 + 16384 - 4);
        new byte[] { 0x21, 0xC0 }.CopyTo(image, 16 + 32768 - 4);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xC022, 0xC020, 0xC021 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 56, 0, 8 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 14, 0, 2 }));
    }

    [Test]
    public void game_calling_a_menu_copied_ram_routine_should_receive_the_routine_before_entry()
    {
        // Arrange
        var image = Menu(204, 0, [0, 0, 0, 0xF0, 1, 0xC0, 0x20, 1, 0, 0, 0, 0xF0, 2, 0xC0, 0x21, 2,
            0, 0, 0, 0xF0, 3, 0xC0, 0x22, 3, 0, 0, 0, 0xF0, 4, 0xC0, 0x30, 4]);
        byte[] copy = [0xA0, 0, 0xB9, 0x80, 0xDA, 0x99, 0x52, 1, 0xC8, 0xC0, 3, 0x90, 0xF5, 0xA9, 0, 0x60];
        copy.CopyTo(image, 16 + 0x1A40);
        new byte[] { 0xA9, 0x26, 0x60 }.CopyTo(image, 16 + 0x1A80);
        new byte[] { 0x20, 0x52, 1, 0x85, 0x34 }.CopyTo(image, 16 + 16384 + 32);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();
        var console = DendyConsole.PowerOn(games[0]);

        // Assert
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(console.Peek(0x7000), Is.EqualTo(0xA0));
        Assert.That(games[0].Trainer.Span.Slice(5, 3).ToArray(), Is.EqualTo(new byte[] { 0x99, 0x52, 1 }));
        Assert.That(games[0].Trainer.Span.Slice(13, 6).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x20, 0xC0, 0xA9, 0x26, 0x60 }));
        Assert.That(games.Skip(1).All(game => game.Trainer.IsEmpty), Is.True);
    }

    [Test]
    public void unused_data_matching_a_ram_call_should_leave_the_game_reset_unchanged()
    {
        // Arrange
        var image = Menu(204, 0, [0, 0, 0, 0xF0, 1, 0xC0, 0x20, 1, 0, 0, 0, 0xF0, 2, 0xC0, 0x21, 2,
            0, 0, 0, 0xF0, 3, 0xC0, 0x22, 3, 0, 0, 0, 0xF0, 4, 0xC0, 0x30, 4]);
        byte[] copy = [0xA0, 0, 0xB9, 0x80, 0xDA, 0x99, 0x52, 1, 0xC8, 0xC0, 3, 0x90, 0xF5, 0xA9, 0, 0x60];
        copy.CopyTo(image, 16 + 0x1A40);
        new byte[] { 0xA9, 0x26, 0x60 }.CopyTo(image, 16 + 0x1A80);
        new byte[] { 0x4C, 0x20, 0xC0, 0x60, 0, 0x20, 0x52, 1, 0x21, 0x53, 2 }.CopyTo(image, 16 + 16384 + 32);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games[0].ResetVector, Is.EqualTo(0xC020));
        Assert.That(games[0].Trainer.IsEmpty, Is.True);
    }

    [Test]
    public void selected_invalid_launch_record_should_stop_before_writing_a_partial_split()
    {
        // Arrange
        var image = Menu(59, 1, [0, 0, 0, 0xF2, 0x67, 0x80, 0x20, 1, 0, 0, 0, 0xF2, 0xC5, 0xC0, 0x21, 2,
            0, 0, 0, 0xF2, 0x99, 0xC0, 0x22, 3, 0, 0, 0, 0xF2, 0x84, 0x20, 0x02, 4]);

        // Act
        Action split = () => new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_200_should_drive_the_high_bank_line_and_mirroring_from_the_same_pin()
    {
        // Arrange
        var full = Start(200, 16, 16);
        var small = Start(200, 8, 8, 1);

        // Act
        full.Write(0x800A, 0);
        small.Write(0x8002, 0);

        // Assert
        Assert.That(Bank(full, 0x8000), Is.EqualTo(20));
        Assert.That(Video(full, 0), Is.EqualTo(80));
        Assert.That(Pages(full), Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(Pages(small), Is.EqualTo(new[] { 3, 4, 3, 4 }));
        small.Write(0x8006, 0);
        Assert.That(Pages(small), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_288_should_latch_mirroring_alongside_the_selected_banks()
    {
        // Arrange
        var console = Start(288, 8, 8);

        // Act
        console.Write(0x8001, 0);

        // Assert
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
        console.Write(0x8021, 0);
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }
}
