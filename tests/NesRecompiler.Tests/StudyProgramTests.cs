using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class StudyProgramTests : BoardFixture
{
    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(bytes => NromCartridge.FromINes(bytes)).ToArray();

    private void Table(byte[] image, int address, params ushort[] pointers)
    {
        var low = (byte)address;
        var high = (byte)(address >> 8);
        byte[] selector = [0xA5, 0x16, 0x0A, 0xAA, 0xBD, low, high, 0x85, 0x11,
            0xBD, (byte)(low + 1), high, 0x85, 0x12, 0x6C, 0x11, 0];
        selector.CopyTo(image, 16 + address - 32768 - selector.Length);
        for (var index = 0; index < pointers.Length; index++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + address - 32768 + index * 2), pointers[index]);
        }
    }

    private byte[] Study()
    {
        var image = Image(241, 16, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 - 4), 0x8000);
        for (var bank = 1; bank < 8; bank++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + 32768 * (bank + 1) - 4), (ushort)(0x8100 + bank));
        }
        byte[] indirect = [0xA2, 0, 0xBD, 0x10, 0x82, 0x9D, 0, 6, 0xE8, 0xE0, 16, 0xD0, 0xF5, 0x4C, 0, 6,
            0xA5, 0x17, 0x8D, 0, 0x80, 0x6C, 0x11, 0];
        indirect.CopyTo(image, 16 + 512);
        byte[] reset = [0xA2, 0, 0xBD, 0x32, 0x82, 0x9D, 0, 6, 0xE8, 0xE0, 16, 0xD0, 0xF5,
            0xA2, 0xFF, 0x4C, 0, 6, 0xA5, 0x17, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF];
        reset.CopyTo(image, 16 + 0x220);
        return image;
    }

    [Test]
    public void study_selector_should_preserve_indirect_entries_and_reset_vectors_in_menu_order()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8118, 0x8106, 0x8120);
        byte[] direct = [0xA9, 0, 0x85, 0x11, 0xA9, 0xA0, 0x85, 0x12, 0xA9, 4, 0x85, 0x17, 0x4C, 0, 0x82];
        direct.CopyTo(image, 16 + 0x106);
        new byte[] { 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x118);
        new byte[] { 0xA9, 1, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x120);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8106, 0xA000, 0x8101 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 24, 16, 4 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 32768), Is.True);
    }

    [Test]
    public void study_selector_should_keep_ram_arguments_for_choices_sharing_one_program()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810C);
        new byte[] { 0xA9, 0x47, 0x8D, 0xFE, 0x7F, 0x4C, 0x11, 0x81,
            0xA9, 0x46, 0x8D, 0xFE, 0x7F, 0xA9, 0x55, 0x8D, 0xFA, 0x7F,
            0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x104);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x47, 0x8D, 0xFE, 0x7F }));
        Assert.That(games[1].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x46, 0x8D, 0xFE, 0x7F }));
    }

    [Test]
    public void study_selector_should_isolate_the_graphics_loaded_by_a_ram_transfer()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x811A);
        byte[] load = [0xA9, 0, 0x85, 0x51, 0xA9, 0xA0, 0x85, 0x52, 0xA9, 5, 0x85, 0x53, 0x20, 0, 0x83,
            0xA9, 4, 0x85, 0x17, 0x4C, 32, 0x82];
        load.CopyTo(image, 16 + 0x104);
        new byte[] { 0xA9, 3, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x11A);
        byte[] setup = [0xA2, 0, 0xBD, 0x10, 0x83, 0x9D, 0, 6, 0xE8, 0xE0, 128, 0xD0, 0xF5, 0x4C, 0, 6,
            0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA5, 0x53, 0x8D, 0, 0x80,
            0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0xA2, 32, 0xA0, 0, 0xB1, 0x51, 0x8D, 7, 0x20];
        setup.CopyTo(image, 16 + 0x300);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(21));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(16));
        Assert.That(games[1].CharacterRom.IsEmpty, Is.True);
    }

    [Test]
    public void study_selector_should_follow_a_ram_handler_that_uses_a_bus_conflict_table()
    {
        // Arrange
        var image = Study();
        byte[] setup = [0xA5, 0x70, 0x0A, 0xAA, 0xBD, 0x11, 0x82, 0x85, 0, 0xBD, 0x10, 0x82,
            0x85, 1, 0xA5, 0x71, 0x0A, 0x48, 0xA8, 0xB1, 0, 0x85, 2, 0xC8, 0xB1, 0, 0x85, 3,
            0xA0, 0, 0xB1, 2, 0x99, 0, 4, 0xC8, 0xD0, 0xF8];
        setup.CopyTo(image, 16 + 0x70);
        for (var index = 0; index < 16; index++)
        {
            image[16 + 0x200 + index] = (byte)index;
        }
        new byte[] { 0x82, 0x12, 0x16, 0x82, 0x21, 0x82,
            0xA0, 4, 0xB9, 0, 0x82, 0x99, 0, 0x82, 0x6C, 0xFC, 0xFF,
            0xA0, 5, 0xB9, 0, 0x82, 0x99, 0, 0x82, 0xA9, 0xA0, 0x20, 0, 7,
            0xA9, 0, 0x99, 0, 0x82, 0xA0, 2, 0xB9, 0, 0x82, 0x99, 0, 0x82,
            0x4C, 0x12, 0x83 }.CopyTo(image, 16 + 0x210);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8104, 0x8312 }));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(21));
    }

    [Test]
    public void study_selector_should_prefer_the_longer_table_that_extends_an_old_one()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        Table(image, 0x8600, 0x8104, 0x810B, 0x8606);
        new byte[] { 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 1, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        new byte[] { 0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x606);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8106, 0x8101, 0x8102 }));
    }

    [Test]
    public void study_selector_should_skip_page_links_and_follow_a_branch_to_an_immediate_switch()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8106, 0x8109, 0x810D);
        new byte[] { 0x4C, 0x80, 0x80, 0xA9, 0x42, 0xD0, 2, 0xA9, 0x47, 0x8D, 0xFE, 7,
            0xA0, 0, 0xB9, 0x22, 0x81, 0x99, 0, 3, 0xC8, 0xC0, 16, 0xD0, 0xF5, 0x4C, 0, 3,
            0xA9, 3, 0x8D, 0, 0x80, 0x4C, 0, 0xC4 }.CopyTo(image, 16 + 0x106);
        new byte[] { 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20, 0xA0, 2, 0x84, 0x11,
            0x20, 0x47, 0x84 }.CopyTo(image, 16 + 0x80);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].Trainer.Span[1], Is.EqualTo(0x42));
        Assert.That(games[1].Trainer.Span[1], Is.EqualTo(0x47));
        Assert.That(games[1].Trainer.Span.Slice(5, 3).ToArray(), Is.EqualTo(new byte[] { 0x4C, 0, 0xC4 }));
    }

    [Test]
    public void study_selector_should_use_the_bank_table_and_pass_the_chosen_variant_to_the_game()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 1, 0x85, 0, 0x4C, 0x0F, 0x81, 0xA9, 0, 0x85, 0,
            0xA2, 0, 0xBD, 0x1F, 0x81, 0x9D, 0, 6, 0xE8, 0xE0, 32, 0x90, 0xF5, 0x4C, 0, 6,
            0xA4, 0, 0xB9, 0x2A, 0x81, 0x8D, 0, 0x80, 0x4C, 6, 0x80, 4, 2 }.CopyTo(image, 16 + 0x104);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 16 }));
        Assert.That(games[0].Trainer.Span[..4].ToArray(), Is.EqualTo(new byte[] { 0xA9, 1, 0x85, 0 }));
        Assert.That(games[1].Trainer.Span[..4].ToArray(), Is.EqualTo(new byte[] { 0xA9, 0, 0x85, 0 }));
    }

    [Test]
    public void study_selector_should_finish_the_transfer_after_initializing_parameters_in_ram()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82, 0xA0, 0, 0xB9, 0x19, 0x81,
            0x99, 0, 4, 0xC8, 0xD0, 0xF7, 0x4C, 0, 4, 0xA9, 3, 0x8D, 0, 0x80,
            0xA9, 0x4C, 0x85, 0xED, 0xA9, 15, 0x85, 0xEE, 0xA9, 0x88, 0x85, 0xEF,
            0x20, 0, 0xA0, 0x20, 0, 0xA1, 0x4C, 0x36, 0xA2 }.CopyTo(image, 16 + 0x104);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[1].ProgramRom.Span[0], Is.EqualTo(12));
        Assert.That(games[1].Trainer.Span.Slice(12, 9).ToArray(),
            Is.EqualTo(new byte[] { 0x20, 0, 0xA0, 0x20, 0, 0xA1, 0x4C, 0x36, 0xA2 }));
    }

    [Test]
    public void study_selector_should_apply_the_copied_graphics_table_before_entering_the_game()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82, 0xA0, 1, 0x20, 0, 0x83,
            0xA9, 5, 0x85, 0x17, 0x4C, 32, 0x82 }.CopyTo(image, 16 + 0x104);
        new byte[] { 0xA2, 0, 0xBD, 0x14, 0x83, 0x9D, 0, 6, 0xE8, 0xE0, 128, 0xD0, 0xF5, 0x4C, 0, 6,
            2, 0x80, 7, 0xC0, 0x98, 0x0A, 0xA8, 0xB9, 0x11, 0x83, 0x85, 7, 0xB9, 0x10, 0x83, 0xA8,
            0x99, 0, 0x80, 0xA9, 0, 0x8D, 6, 0x20 }.CopyTo(image, 16 + 0x300);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(30));
    }

    [Test]
    public void study_selector_should_preserve_an_embedded_program_entered_after_a_graphics_copy()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810C);
        new byte[] { 0xA9, 0xA0, 0x20, 0, 7, 0x4C, 0x83, 0xE2, 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0xE283));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(1));
        Assert.That(games[0].ProgramRom.Length, Is.EqualTo(32768));
    }

    [Test]
    public void study_selector_should_declare_the_keyboard_only_for_programs_scanning_the_matrix()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        byte[] scan = [0xA9, 5, 0x8D, 0x16, 0x40, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xA2, 0,
            0xA9, 4, 0x8D, 0x16, 0x40, 0xA0, 10, 0x88, 0xD0, 0xFD, 0xEA, 0xEA, 0xAD, 0x17, 0x40,
            0x4A, 0x29, 15, 0x9D, 0x33, 6, 0xA9, 6, 0x8D, 0x16, 0x40, 0xA0, 10, 0x88, 0xD0, 0xFD,
            0xEA, 0xEA, 0xAD, 0x17, 0x40, 0x2A, 0x2A, 0x2A, 0x29, 0xF0];
        scan.CopyTo(image, 16 + 2 * 32768 + 1024);
        scan.AsSpan(0, 31).CopyTo(image.AsSpan(16 + 6 * 32768 + 1024));

        // Act
        var games = new CartridgeSplitter().Split(image);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(games[0]));

        // Assert
        Assert.That(games[0][7] & 12, Is.EqualTo(8));
        Assert.That(games[0][15], Is.EqualTo(0x26));
        Assert.That(console.Read(0x4017) & 30, Is.EqualTo(30));
        Assert.That(games[1][15], Is.Zero);
    }

    [Test]
    public void nes2_subor_keyboard_should_power_on_with_all_matrix_lines_released()
    {
        // Arrange
        var image = Image(0, 2, 1, 0);
        image[15] = 0x26;

        // Act
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Assert
        Assert.That(console.Keys, Is.EqualTo(SuborKeys.Parse("-")));
    }

    [Test]
    public void study_selector_should_keep_the_shared_pattern_routine_without_copying_the_dispatch_menu()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 4, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 1, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        var bank = 16 + 4 * 32768;
        byte[] call = [0xA2, 0, 0xBD, 0xB6, 0xFF, 0x9D, 0, 6, 0xE8, 0xE0, 0x60, 0xD0, 0xF5, 0x60,
            0xA2, 0, 0xBD, 0xD4, 0xFF, 0x9D, 0xD4, 0xFF, 0xA9, 0, 0x8D, 1, 0x20, 0x4C, 0, 0xCE];
        call.CopyTo(image, bank + 0x7FA8);
        new byte[] { 0xA5, 0xA0, 0x48, 0xA5, 0xA1, 0x48, 0xA5, 0xA2, 0x48, 0xA5, 0xA3, 0x48 }
            .CopyTo(image, 16 + 0x4E00);
        new byte[] { 0xA0, 5, 0xB9, 5, 0xCF, 0x99, 5, 0xCF, 0xA9, 0, 0x8D, 0, 0x20 }
            .CopyTo(image, 16 + 0x4E4D);
        new byte[] { 0xA2, 4, 0xBD, 5, 0xCF, 0x9D, 5, 0xCF, 0xA9, 0, 0x8D, 0, 0x20 }
            .CopyTo(image, 16 + 0x4EAC);
        new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }.CopyTo(image, 16 + 0x4F05);

        // Act
        var game = Games(image)[0];
        var console = DendyConsole.PowerOn(game);
        var routine = console.Read(0xCE00);
        var menu = console.Read(0x8100);
        console.Write(0x8000, 4);
        var main = console.Read(0x8000);
        console.Write(0x8000, 5);

        // Assert
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 4, 0x8D, 0, 0x80 }));
        Assert.That(routine, Is.EqualTo(0xA5));
        Assert.That(menu, Is.Zero);
        Assert.That(main, Is.EqualTo(16));
        Assert.That(console.Read(0x8000), Is.EqualTo(20));
    }

    [Test]
    public void study_selector_should_attach_the_pattern_source_selected_by_a_ram_copy_loop()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 5, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 1, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        var bank = 16 + 5 * 32768;
        byte[] service = [0xA0, 7, 0xB9, 0x48, 0xD2, 0x99, 0x48, 0xD2, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
            0xAD, 2, 0x20, 0x10, 0xFB, 0xAD, 2, 0x20, 0x30, 0xFB, 0xA9, 0, 0x8D, 6, 0x20, 0xA9, 0, 0x8D,
            6, 0x20, 0x85, 0, 0xEA, 0xA8, 0xA5, 2, 0x85, 1, 0xB1, 0, 0x8D, 7, 0x20, 0xE6, 0,
            0xD0, 0xF7, 0xE6, 1, 0xA5, 1, 0xC5, 3, 0xD0, 0xF0, 0xA0, 0, 0xB9, 0x47, 0xF5, 0x99, 0x47, 0xF5, 0x60];
        service.CopyTo(image, bank + 0x5200);
        image[bank + 0x524F] = 7;
        new byte[] { 0xA2, 0, 0xBD, 0, 0xD2, 0x9D, 0, 7, 0xE8, 0xD0, 0xF7, 0x60 }
            .CopyTo(image, bank + 0x5250);

        // Act
        var game = Games(image)[0];
        var console = DendyConsole.PowerOn(game);
        console.Write(0xD24F, 7);
        var pattern = console.Read(0xC000);
        console.Write(0xF547, 0);
        image[bank + 0x523C] = 0xEF;
        var branchToRead = Games(image)[0];
        image[16 + 7 * 32768 + 0x7547] = 5;
        var restore = DendyConsole.PowerOn(Games(image)[0]);
        restore.Write(0xD24F, 7);
        restore.Write(0xF547, restore.Read(0xF547));

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(241));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(pattern, Is.EqualTo(30));
        Assert.That(console.Read(0x8000), Is.EqualTo(20));
        Assert.That(branchToRead.MapperNumber, Is.EqualTo(241));
        Assert.That(restore.Read(0x8000), Is.EqualTo(20));
    }

    [Test]
    public void study_selector_should_preserve_the_stack_index_for_a_program_starting_with_txs()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 2, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        image[16 + 65536 + 0x102] = 0x9A;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA2, 255, 0x4C, 2, 0x81 }));
        Assert.That(games[1].ResetVector, Is.EqualTo(0x8106));
    }

    [Test]
    public void study_selector_should_keep_companion_banks_referenced_by_the_copied_service_routine()
    {
        // Arrange
        var image = Study();
        Table(image, 0x8100, 0x8104, 0x810B);
        new byte[] { 0xA9, 6, 0x85, 0x17, 0x4C, 32, 0x82, 0xA9, 1, 0x85, 0x17, 0x4C, 32, 0x82 }
            .CopyTo(image, 16 + 0x104);
        var bank = 16 + 6 * 32768;
        byte[] copy = [0xA9, 0, 0x85, 0x50, 0x85, 0x52, 0xA9, 0xF0, 0x85, 0x51, 0xA9, 5, 0x85, 0x53,
            0xA0, 0, 0xB1, 0x50, 0x91, 0x52, 0xC8, 0xD0, 0xF9, 0xE6, 0x51, 0xE6, 0x53, 0xA5, 0x51,
            0xC9, 0xF2, 0x90, 0xEF];
        byte[] service = [0xAD, 0xF1, 0xFF, 0x8D, 0x70, 0x8F, 0x20, 0, 0xBF,
            0xAD, 0xF0, 0xFF, 0x8D, 0x70, 0x8F, 0x20, 0, 0xF5, 0xAD, 0xF3, 0xFF, 0x8D, 0x70, 0x8F, 0x60];
        copy.CopyTo(image, bank + 0x7000);
        service.CopyTo(image, bank + 0x7080);
        new byte[] { 7, 5, 3, 6 }.CopyTo(image, bank + 0x7FF0);

        // Act
        var game = Games(image)[0];
        var console = DendyConsole.PowerOn(game);
        console.Write(0x8F70, 5);
        var first = console.Read(0x8000);
        console.Write(0x8F70, 7);
        var second = console.Read(0x8000);
        console.Write(0x8F70, 6);

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(241));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(3 * 32768));
        Assert.That(first, Is.EqualTo(20));
        Assert.That(second, Is.EqualTo(28));
        Assert.That(console.Read(0x8000), Is.EqualTo(24));
    }
}
