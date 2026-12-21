using NesRecompiler.Runtime;
using NesRecompiler.Splitting;

namespace NesRecompiler.Tests;

public sealed class ControllerSplitTests : BoardFixture
{
    [Test]
    public void controller_menu_should_follow_cursor_order_and_keep_ram_consumed_after_the_bank_switch()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        var original = image.ToArray();

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(image, Is.EqualTo(original));
        Assert.That(games, Has.Length.EqualTo(3));
        CheckGame(games[0], 2, 3, 0x5A);
        CheckGame(games[1], 1, 2, 0x5B);
        CheckGame(games[2], 3, 1, 0x58);
    }

    [Test]
    public void controller_menu_should_use_the_observed_jump_even_when_the_game_has_another_reset_vector()
    {
        // Arrange
        var image = Collection(66, [0x23, 0x31, 0x12]);
        Put(image, 0x8203, [0x4C, 0x80, 0x80]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x80C0, [0x4C, 0xC0, 0x80], bank);
            Put(image, 0xFFFC, [0xC0, 0x80], bank);
        }

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        CheckGame(games[0], 2, 3, 0x5A);
        CheckGame(games[1], 3, 1, 0x5B);
        CheckGame(games[2], 1, 2, 0x58);
    }

    [Test]
    public void repeated_start_to_the_same_program_should_not_turn_a_title_screen_into_a_collection()
    {
        // Arrange
        var image = Collection(11, [0x21, 0x21, 0x21]);
        Put(image, 0x81A0, [0xA9, 0x41]);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.Empty);
    }

    [Test]
    public void repeated_banks_should_keep_distinct_menu_settings_until_the_cursor_wraps()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x32, 0x21, 0x13]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(5));
        CheckGame(result.Games[2], 2, 3, 0x58);
        CheckGame(result.Games[3], 1, 2, 0x59);
        CheckGame(result.Games[4], 3, 1, 0x5E);
    }

    [Test]
    public void clearing_an_indexed_page_should_not_turn_dummy_reads_into_required_startup_data()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0xFFFC, [0, 0x83]);
        Put(image, 0x8300, [0xA2, 0, 0xA9, 0x55, 0x9D, 0, 5, 0xE8, 0xD0, 0xFA, 0x4C, 0, 0x81]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0xFFFC, [0, 0x83], bank);
            Put(image, 0x8300, [0xA2, 0, 0xA9, 0, 0x9D, 0, 5, 0xE8, 0xD0, 0xFA, 0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[1], 1, 2, 0x5B);
    }

    [Test]
    public void controller_handover_should_keep_switchable_lower_banks_and_restore_the_menu_argument()
    {
        // Arrange
        var source = Collection(11, [16, 8, 24]);
        var image = Image(232, 16, 0);
        source.AsSpan(16, 16384).CopyTo(image.AsSpan(16));
        Put(image, 0xFFFC, [0, 0x81], 1);
        Put(image, 0x8200, [0x8D, 0, 0x90, 0x6C, 0xFC, 0xFF]);
        for (var group = 1; group <= 3; group++)
        {
            var upper = 2 * group + 1;
            Put(image, 0xFFFC, [0x80, 0xC0], upper);
            Put(image, 0xC080, [
                0xA5, 0x23, 0x85, 2, 0xA9, 1, 0x8D, 0, 0xC0, 0xAD, 0, 0x80, 0x85, 3,
                0x4C, 0x8E, 0xC0], upper);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        Assert.That(game.ProgramRom.Length, Is.EqualTo(65536));
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(2), Is.EqualTo(0x5A));
        Assert.That(console.Peek(3), Is.EqualTo(18));
    }

    [Test]
    public void writing_the_selected_banks_again_should_keep_the_fixed_image()
    {
        // Arrange
        var image = Collection(66, [0x23, 0x31, 0x12]);
        for (var bank = 1; bank <= 3; bank++)
        {
            var selection = new byte[] { 0, 0x12, 0x23, 0x31 };
            Put(image, 0xFFFC, [0, 0x83], bank);
            Put(image, 0x8300, [0xA9, selection[bank], 0x8D, 0, 0x80, 0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[1], 3, 1, 0x5B);
    }

    [Test]
    public void handover_should_keep_launch_arguments_even_when_the_game_reads_them_after_boot()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0xFFFC, [0, 0x83], bank);
            Put(image, 0x8300, [0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8, 0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        var game = NromCartridge.FromINes(result.Games[1]);
        var console = DendyConsole.PowerOn(game);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game));
        var readFrame = -1;
        console.Cpu.DataRead += address =>
        {
            if (address == 0x23)
            {
                readFrame = console.Frame;
            }
        };
        for (var frame = 0; frame < 12; frame++)
        {
            console.RunFrame(program);
            Assert.That(console.Peek(0x23), Is.EqualTo(0x5B), $"Frame {frame}, PC {console.Cpu.ProgramCounter:X4}");
        }
        Assert.That(readFrame, Is.EqualTo(8), $"PC {console.Cpu.ProgramCounter:X4}");
        Assert.That(console.Peek(2), Is.EqualTo(0x5B));
    }

    [Test]
    public void a_late_call_should_keep_the_stack_page_routine_copied_by_a_returning_launcher_and_its_argument()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        byte[] launcher = [0x8D, 0xFF, 0x9F, 0x20, 0, 0x85, 0xA5, 0x23, 0x8D, 0x4E, 1, 0x4C, 0, 0x83];
        Put(image, 0x8103, [(byte)(launcher.Length - 1)]);
        Put(image, 0x8200, launcher);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8500, [0xA2, 5, 0xBD, 0x20, 0x85, 0x9D, 0x50, 1, 0xCA, 0x10, 0xF7, 0x60], bank);
            Put(image, 0x8520, [0xAD, 0x4E, 1, 0x49, 0x11, 0x60], bank);
            Put(image, 0x8300, [
                0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8,
                0x20, 0x50, 1, 0x85, 2, 0x4C, 0x0F, 0x83], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[1]);
        var console = DendyConsole.PowerOn(game);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game));
        for (var frame = 0; frame < 8; frame++)
        {
            console.RunFrame(program);
        }
        Assert.That(console.Peek(2), Is.Zero);
        Assert.That(console.Peek(0x150), Is.EqualTo(0xAD));
        console.RunFrame(program);
        Assert.That(console.Peek(2), Is.EqualTo(0x5B ^ 0x11));
    }

    [Test]
    public void unused_stack_page_writes_during_launch_should_not_change_the_selected_images()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x814D, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [0xA9, 0x6B, 0x8D, 0x50, 1, 0x4C, 0xA0, 0x81]);
        var other = image.ToArray();
        Put(other, 0x8501, [0x7F]);
        var splitter = new CartridgeSplitter();

        // Act
        var first = splitter.Inspect(image);
        var second = splitter.Inspect(other);

        // Assert
        Assert.That(first.FromController, Is.True, first.Reason);
        Assert.That(second.FromController, Is.True, second.Reason);
        Assert.That(first.Games, Has.Length.EqualTo(3));
        Assert.That(first.Games, Is.EqualTo(second.Games));
    }

    [Test]
    public void handover_should_restore_mmc3_bank_modes_graphics_and_the_selected_register_inside_each_group()
    {
        // Arrange
        var source = Collection(11, [0xCA, 0xC8, 0xCB]);
        var image = Image(52, 32, 64);
        source.AsSpan(16, 8192).CopyTo(image.AsSpan(16));
        Put(image, 0xFFFC, [0, 0x81], 7);
        byte[] launcher = [
            0x8D, 0, 0x60,
            0xA9, 0xC6, 0x8D, 0, 0x80, 0xA9, 5, 0x8D, 1, 0x80,
            0xA9, 0xC2, 0x8D, 0, 0x80, 0xA9, 15, 0x8D, 1, 0x80,
            0xA9, 1, 0x8D, 0, 0xA0, 0x6C, 0xFC, 0xFF];
        Put(image, 0x8103, [(byte)(launcher.Length - 1)]);
        Put(image, 0x8200, launcher);
        foreach (var group in new[] { 0, 2, 3 })
        {
            Put(image, 0xFFFC, [0x80, 0xE0], group * 4 + 3);
            Put(image, 0xE080, [
                0xA5, 0x23, 0x85, 2, 0xAD, 0, 0xC0, 0x85, 3, 0x4C, 0x89, 0xE0], group * 4 + 3);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        Assert.That(game.MapperNumber, Is.EqualTo(4));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(131072));
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(2), Is.EqualTo(0x5A));
        Assert.That(console.Peek(3), Is.EqualTo(37));
        Assert.That(Banks(console), Is.EqualTo(new[] { 14, 1, 5, 15 }));
        Assert.That(Video(console, 0), Is.EqualTo(15));
        console.Write(0x8001, 29);
        Assert.That(Video(console, 0), Is.EqualTo(29));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mmc3_handover_should_keep_the_menus_frame_counter_until_the_game_finishes_its_interruptible_wait()
    {
        // Arrange
        var image = InterruptibleMenu(0x40);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        CheckInterruptibleWait(result, 0x40);
    }

    [Test]
    public void mmc3_handover_should_infer_the_late_mask_when_the_menu_never_wrote_the_frame_counter()
    {
        // Arrange
        var image = InterruptibleMenu(null);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        CheckInterruptibleWait(result, 0xC0);
    }

    [Test]
    public void mmc3_handover_should_respect_an_explicit_zero_written_to_the_frame_counter()
    {
        // Arrange
        var image = InterruptibleMenu(0);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[1]);
        var console = DendyConsole.PowerOn(game, true);
        var program = new MenuProgram().Bind(game);
        var settings = WatchFrameCounter(console);
        for (var step = 0; step < 128 && console.Cpu.ProgramCounter != 0xE080; step++)
        {
            program.Step(console.Cpu);
        }
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0xE080));
        Assert.That(settings, Is.Empty);
    }

    private byte[] InterruptibleMenu(byte? setting)
    {
        var source = Collection(11, [0xCA, 0xC8, 0xCB]);
        var image = Image(52, 32, 64);
        source.AsSpan(16, 8192).CopyTo(image.AsSpan(16));
        Put(image, 0xFFFC, [0, 0x81], 7);
        if (setting is byte mode)
        {
            Put(image, 0x810D, [0xA9, mode, 0x8D, 0x17, 0x40, 0x4C, 0x20, 0x81]);
        }
        Put(image, 0x8200, [0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF]);
        foreach (var group in new[] { 0, 2, 3 })
        {
            var bank = group * 4 + 3;
            Put(image, 0xFFFC, [0x80, 0xE0, 0xC0, 0xE0], bank);
            Put(image, 0xE080, [
                0x58, 0xA0, 4, 0x2C, 2, 0x20, 0x10, 0xFB, 0x88, 0xD0, 0xF8,
                0xA9, 0xC0, 0x8D, 0x17, 0x40, 0xA5, 0x23, 0x85, 2, 0x4C, 0x94, 0xE0], bank);
            Put(image, 0xE0C0, [0x8D, 0, 0xE0, 0x40], bank);
        }
        return image;
    }

    private void CheckInterruptibleWait(CartridgeSplit result, byte expected)
    {
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[1]);
        var console = DendyConsole.PowerOn(game, true);
        var settings = WatchFrameCounter(console);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game));
        for (var frame = 0; frame < 10; frame++)
        {
            console.RunFrame(program);
        }
        Assert.That(settings, Is.EqualTo(new byte[] { expected, 0xC0 }));
        Assert.That(console.Peek(2), Is.EqualTo(0x5B));
    }

    private List<byte> WatchFrameCounter(DendyConsole console)
    {
        var settings = new List<byte>();
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Kind: BusAccessKind.Write, Address: Ports.AudioFrameCounter })
            {
                settings.Add(access.Value);
            }
        };
        return settings;
    }

    [Test]
    public void right_should_reach_the_next_page_even_when_it_starts_with_the_same_game()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x32, 0x13]);
        Put(image, 0x815E, [2]);
        Put(image, 0x8156, [0x4C, 0x70, 0x81]);
        Put(image, 0x8170, [
            0xA5, 0x11, 0x29, 0x80, 0xF0, 6, 0xA5, 0x13, 0x49, 2, 0x85, 0x13, 0x4C, 0x20, 0x81]);
        Put(image, 0x81A0, [
            0xA5, 0x10, 0x05, 0x13, 0xAA, 0x49, 0x5A, 0x85, 0x23, 0xBD, 0xC0, 0x81, 0x4C, 0, 3]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(4));
        CheckGame(result.Games[0], 2, 3, 0x5A);
        CheckGame(result.Games[1], 1, 2, 0x5B);
        CheckGame(result.Games[2], 2, 3, 0x58);
        CheckGame(result.Games[3], 3, 1, 0x59);
    }

    [Test]
    public void a_delayed_title_screen_should_not_hide_a_menu_that_uses_a_to_launch_and_select_to_move()
    {
        // Arrange
        var image = Collection(66, [0x23, 0x31, 0x12]);
        Put(image, 0x814A, [1]);
        Put(image, 0x8153, [4]);
        Put(image, 0xFFFC, [0, 0x84]);
        Put(image, 0x8400, [
            0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40, 0xA2, 8, 0xAD, 0x16, 0x40,
            0xCA, 0xD0, 0xFA, 0xA2, 12, 0x2C, 2, 0x20, 0x10, 0xFB, 0xCA, 0xD0, 0xF8, 0x4C, 0, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[2], 1, 2, 0x58);
    }

    [Test]
    public void direct_launch_should_not_need_a_valid_reset_vector_in_the_selected_program()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8203, [0x4C, 0x80, 0x80]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0xFFFC, [0, 0], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[0], 2, 3, 0x5A);
    }

    [Test]
    public void a_menu_may_transfer_control_in_rom_when_the_bank_changes_under_the_next_instruction()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x81AB, [0x8D, 0xFF, 0x9F]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x81AE, [0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[2], 3, 1, 0x58);
    }

    [Test]
    public void a_table_copied_by_the_launcher_should_still_fit_in_the_startup_area()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x814D, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [0xA2, 0, 0x8A, 0x9D, 0, 6, 0xE8, 0xD0, 0xF9, 0x4C, 0xA0, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        var game = NromCartridge.FromINes(result.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(2), Is.EqualTo(0x5A));
        for (var index = 0; index < 256; index++)
        {
            Assert.That(console.Peek((ushort)(0x0600 + index)), Is.EqualTo(index));
        }
    }

    [Test]
    public void a_locked_group_should_keep_bank_selection_writes_at_the_bottom_of_the_program_window()
    {
        // Arrange
        var source = Collection(11, [0x40, 0x20, 0x60]);
        var image = Image(265, 32, 0);
        source.AsSpan(16, 16384).CopyTo(image.AsSpan(16));
        Put(image, 0xFFFC, [0, 0x81], 3);
        Put(image, 0x8103, [8]);
        Put(image, 0x8200, [0xAA, 0xA9, 0, 0x9D, 0, 0xA0, 0x6C, 0xFC, 0xFF]);
        for (var group = 1; group <= 3; group++)
        {
            var upper = 4 * group + 3;
            Put(image, 0xFFFC, [0x80, 0xC0], upper);
            Put(image, 0xC080, [
                0xA9, 1, 0x8D, 0, 0x80, 0xAD, 0, 0x80, 0x85, 3, 0x4C, 0x8A, 0xC0], upper);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(3), Is.EqualTo(34));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
    }

    [Test]
    public void navigation_should_stop_at_a_clamped_last_row()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8161, [0xA9, 2]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[2], 3, 1, 0x58);
    }

    [Test]
    public void a_menu_that_ignores_start_during_cursor_animation_should_retry_after_release()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8147, [0x4C, 0, 0x85]);
        Put(image, 0x8165, [0x4C, 0x20, 0x85]);
        Put(image, 0x8500, [
            0xA5, 0x13, 0xF0, 5, 0xC6, 0x13, 0x4C, 0x20, 0x81,
            0xA5, 0x11, 0x29, 8, 0xF0, 3, 0x4C, 0xA0, 0x81, 0x4C, 0x50, 0x81]);
        Put(image, 0x8520, [0xA9, 12, 0x85, 0x13, 0x4C, 0x20, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[0], 2, 3, 0x5A);
        CheckGame(result.Games[1], 1, 2, 0x5B);
        CheckGame(result.Games[2], 3, 1, 0x58);
    }

    [Test]
    public void a_board_with_private_mmc3_registers_should_restore_the_live_banks_and_preserve_inversion()
    {
        // Arrange
        var source = Collection(11, [8, 16, 0]);
        var image = Image(176, 32, 64);
        source.AsSpan(16, 8192).CopyTo(image.AsSpan(16));
        Put(image, 0xFFFC, [0, 0x81], 15);
        byte[] launcher = [
            0x8D, 0x11, 0x50, 0x0A, 0x8D, 0x12, 0x50, 0xA9, 0x12, 0x8D, 0x10, 0x50,
            0xA9, 0xC7, 0x8D, 0, 0x80, 0xA9, 13, 0x8D, 1, 0x80,
            0xA9, 0xC2, 0x8D, 0, 0x80, 0xA9, 5, 0x8D, 1, 0x80, 0x6C, 0xFC, 0xFF];
        Put(image, 0x8103, [(byte)(launcher.Length - 1)]);
        Put(image, 0x8200, launcher);
        for (var group = 0; group < 3; group++)
        {
            Put(image, 0xFFFC, [0x80, 0xE0], group * 4 + 3);
            Put(image, 0xE080, [0xAD, 0, 0xA0, 0x85, 3, 0x4C, 0x85, 0xE0], group * 4 + 3);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(Banks(console), Is.EqualTo(new[] { 14, 13, 0, 15 }));
        Assert.That(console.Peek(3), Is.EqualTo(29));
        Assert.That(Video(console, 0), Is.EqualTo(133));
        console.Write(0x8001, 24);
        Assert.That(Video(console, 0), Is.EqualTo(152));
    }

    [Test]
    public void graphics_switching_available_after_the_menu_locks_a_program_should_survive_the_cut()
    {
        // Arrange
        var source = Collection(11, [0x0C, 0x15, 0x01]);
        var image = Image(41, 16, 16);
        source.AsSpan(16, 32768).CopyTo(image.AsSpan(16));
        Put(image, 0x8103, [6]);
        Put(image, 0x8200, [0xAA, 0x9D, 0, 0x60, 0x6C, 0xFC, 0xFF]);
        foreach (var bank in new[] { 1, 4, 5 })
        {
            Put(image, 0xFFFC, [0x80, 0x80], bank);
            Put(image, 0x8080, [0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(Video(console, 0), Is.EqualTo(32));
        console.Write(0x8000, 3);
        Assert.That(Video(console, 0), Is.EqualTo(56));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(NromCartridge.FromINes(result.Games[2]).CharacterRom.Length, Is.EqualTo(8192));
    }

    [Test]
    public void fixed_program_mode_with_live_mmc3_graphics_should_decline_a_partial_extraction()
    {
        // Arrange
        var source = Collection(11, [0x60, 0x50, 0x70]);
        var image = Image(49, 8, 64);
        source.AsSpan(16, 131072).CopyTo(image.AsSpan(16));
        Put(image, 0x8200, [0x8D, 0, 0x60, 0x6C, 0xFC, 0xFF]);
        var card = NromCartridge.FromINes(image);
        var session = new MenuSession(card, new MenuProgram().Bind(card), false);

        // Act
        Action explore = () => new ControllerMenu(session).Explore();

        // Assert
        Assert.That(explore, Throws.TypeOf<InvalidDataException>());
        Assert.That(session.Handoffs, Is.GreaterThan(0));
    }

    [Test]
    public void an_unbounded_low_register_must_not_silently_lose_switchable_graphics()
    {
        // Arrange
        var image = Collection(113, [0x10, 0x08, 0x18]);
        Put(image, 0x8200, [0x8D, 0, 0x41, 0x6C, 0xFC, 0xFF]);
        var card = NromCartridge.FromINes(image);
        var session = new MenuSession(card, new MenuProgram().Bind(card), false);

        // Act
        Action explore = () => new ControllerMenu(session).Explore();

        // Assert
        Assert.That(explore, Throws.TypeOf<InvalidDataException>());
        Assert.That(session.Handoffs, Is.GreaterThan(0));
    }

    [Test]
    public void opening_a_menu_with_start_should_allow_another_button_to_confirm_each_game()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8147, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [
            0xA5, 0x11, 0x29, 8, 0xF0, 5, 0xE6, 0x18, 0x4C, 0x20, 0x81,
            0xA5, 0x18, 0xD0, 3, 0x4C, 0x20, 0x81,
            0xA5, 0x11, 0x29, 1, 0xF0, 3, 0x4C, 0xA0, 0x81, 0x4C, 0x50, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[1], 1, 2, 0x5B);
    }

    [Test]
    public void a_selection_read_by_the_game_late_should_survive_even_if_the_launcher_only_reads_it()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8080, [0xA5, 0x10], bank);
            Put(image, 0xFFFC, [0, 0x83], bank);
            Put(image, 0x8300, [0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8, 0x4C, 0x80, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        var game = NromCartridge.FromINes(result.Games[2]);
        var console = DendyConsole.PowerOn(game);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game));
        for (var frame = 0; frame < 10; frame++)
        {
            console.RunFrame(program);
        }
        Assert.That(console.Peek(2), Is.EqualTo(2));
    }

    [Test]
    public void an_autoplay_timer_should_not_be_mistaken_for_controller_selection()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8125, [0x4C, 0, 0x85]);
        Put(image, 0x8150, [0x4C, 0x20, 0x81]);
        Put(image, 0x8500, [
            0xE6, 0x10, 0xA5, 0x10, 0xC9, 3, 0x90, 4, 0xA9, 0, 0x85, 0x10,
            0xA9, 1, 0x8D, 0x16, 0x40, 0x4C, 0x2A, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.False);
        Assert.That(result.Games, Is.Empty);
    }

    [Test]
    public void handover_should_keep_the_accumulator_when_no_nonzero_ram_needs_restoring()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x81A0, [0xA6, 0x10, 0xBD, 0xC0, 0x81, 0x4C, 0, 3]);
        Put(image, 0x8103, [13]);
        Put(image, 0x8200, [0x8D, 0xFF, 0x9F, 0xA9, 0, 0x85, 0x11, 0x85, 0x12, 0xA9, 0x5A, 0x4C, 0x80, 0x80]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8080, [0x85, 2, 0x4C, 0x82, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        var game = NromCartridge.FromINes(result.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(2), Is.EqualTo(0x5A));
    }

    [Test]
    public void a_call_from_ram_into_a_new_program_should_use_the_called_entry()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8203, [0x20, 0x80, 0x80]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0xFFFC, [0xC0, 0x80], bank);
            Put(image, 0x80C0, [0x4C, 0xC0, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[1], 1, 2, 0x5B);
    }

    [Test]
    public void a_stack_pull_should_keep_the_received_byte_and_ignore_the_unused_stack_slot()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x810D, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [0xA9, 0x5D, 0x8D, 0xFD, 1, 0xA9, 0x6E, 0x8D, 0xFE, 1, 0x4C, 0x20, 0x81]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8080, [0x68, 0x85, 2, 0x4C, 0x83, 0x80], bank);
        }
        var other = image.ToArray();
        Put(other, 0x8501, [0x7F]);
        var splitter = new CartridgeSplitter();

        // Act
        var first = splitter.Inspect(image);
        var second = splitter.Inspect(other);

        // Assert
        Assert.That(first.FromController, Is.True, first.Reason);
        Assert.That(second.FromController, Is.True, second.Reason);
        Assert.That(first.Games, Has.Length.EqualTo(3));
        Assert.That(first.Games, Is.EqualTo(second.Games));
        var game = NromCartridge.FromINes(first.Games[0]);
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game)));
        Assert.That(console.Peek(2), Is.EqualTo(0x6E));
    }

    [Test]
    public void a_temporary_rom_call_during_loading_should_wait_for_the_jump_after_it_returns_to_ram()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8103, [8]);
        Put(image, 0x8200, [0x8D, 0xFF, 0x9F, 0x20, 0, 0x83, 0x4C, 0x80, 0x80]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8300, [
                0xA9, 12, 0x85, 0x19, 0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8,
                0xC6, 0x19, 0xD0, 0xF2, 0x60], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        Assert.That(result.Frames, Is.GreaterThan(300));
        CheckGame(result.Games[1], 1, 2, 0x5B);
    }

    [Test]
    public void the_game_should_read_its_original_stack_byte_after_the_startup_code_restores_cpu_flags()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x81A0, [0xA6, 0x10, 0xBD, 0xD0, 0x81, 0x8D, 0xFD, 1, 0xBD, 0xC0, 0x81, 0x4C, 0, 3]);
        byte[] values = [0, 0x5D, 0x81];
        Put(image, 0x81D0, values);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8080, [0xAD, 0xFD, 1, 0x85, 2, 0x4C, 0x85, 0x80], bank);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var compiler = new MenuProgram();
        for (var index = 0; index < 3; index++)
        {
            var game = NromCartridge.FromINes(result.Games[index]);
            var console = DendyConsole.PowerOn(game);
            var program = compiler.Bind(game);
            for (var step = 0; step < 120 && console.Cpu.ProgramCounter != 0x8080; step++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8080));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            Assert.That(console.Cpu.State.X, Is.EqualTo(index));
            Assert.That(console.Cpu.State.Accumulator, Is.EqualTo(image[16 + 0x1C0 + index]));
            Assert.That(console.Cpu.State.Status & 0x82, Is.Zero);
            console.RunFrame(program);
            Assert.That(console.Peek(2), Is.EqualTo(values[index]));
        }
    }

    [Test]
    public void a_cooldown_between_direction_presses_should_not_look_like_the_last_entry()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8150, [0x4C, 0, 0x85]);
        Put(image, 0x8165, [0x4C, 0x20, 0x85]);
        Put(image, 0x8500, [
            0xA5, 0x13, 0xF0, 5, 0xC6, 0x13, 0x4C, 0x20, 0x81,
            0xA5, 0x11, 0x29, 0x20, 0x4C, 0x54, 0x81]);
        Put(image, 0x8520, [0xA9, 18, 0x85, 0x13, 0x4C, 0x20, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[2], 3, 1, 0x58);
    }

    [Test]
    public void a_temporary_bank_used_by_the_menu_should_yield_to_the_final_jump_from_ram()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x13]);
        Put(image, 0x81A8, [0xA9, 0x11, 0x4C, 0, 3]);
        Put(image, 0x8103, [11]);
        Put(image, 0x8200, [
            0x8D, 0xFF, 0x9F, 0x4C, 0, 0x84,
            0x8D, 0xFF, 0x9F, 0x4C, 0x80, 0x80]);
        Put(image, 0x8400, [0xBD, 0x20, 0x84, 0x4C, 6, 3], 1);
        Put(image, 0x8420, [0x32, 0x13], 1);
        Put(image, 0x9FFF, [0xFF], 1);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        CheckGame(result.Games[0], 2, 3, 0x5A);
        CheckGame(result.Games[1], 3, 1, 0x5B);
    }

    [Test]
    public void address_selected_graphics_should_keep_the_game_banks_and_low_register_after_handover()
    {
        // Arrange
        var source = Collection(11, [0x84, 0x06]);
        var image = Image(225, 8, 8);
        source.AsSpan(16, 32768).CopyTo(image.AsSpan(16));
        Put(image, 0x8103, [11]);
        Put(image, 0x8200, [0xAA, 0xA9, 0x0D, 0x8D, 0xF2, 0x5F, 0x9D, 0, 0x81, 0x6C, 0xFC, 0xFF]);
        Put(image, 0xFFFC, [0x80, 0x80], 3);
        Put(image, 0x8080, [0xAD, 0xF2, 0x5F, 0x85, 2, 0x8D, 0x85, 0x81, 0x4C, 0x88, 0x80], 3);
        Put(image, 0xFFFC, [0x80, 0x80], 2);
        Put(image, 0x8080, [
            0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8,
            0xAD, 0xF2, 0x5F, 0x85, 2, 0x8D, 7, 0x81, 0x4C, 0x92, 0x80], 2);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var compiler = new MenuProgram();
        for (var index = 0; index < 2; index++)
        {
            var game = NromCartridge.FromINes(result.Games[index]);
            Assert.That(game.ProgramRom.Length, Is.EqualTo(32768));
            Assert.That(game.CharacterRom.Length, Is.EqualTo(16384));
            var console = DendyConsole.PowerOn(game);
            var program = compiler.Bind(game);
            for (var frame = 0; frame < 12; frame++)
            {
                console.RunFrame(program);
            }
            Assert.That(console.Peek(2), Is.EqualTo(13));
            Assert.That(Video(console, 0), Is.EqualTo(40 + index * 16));
            var port = new ushort[] { 0x8184, 0x8106 };
            console.Write(port[index], 0);
            Assert.That(Video(console, 0), Is.EqualTo(32 + index * 16));
        }
    }

    [Test]
    public void changing_an_address_line_should_preserve_graphics_even_without_a_low_register()
    {
        // Arrange
        var source = Collection(11, [0x44, 0x26]);
        var image = Image(59, 8, 8);
        source.AsSpan(16, 32768).CopyTo(image.AsSpan(16));
        Put(image, 0x8103, [6]);
        Put(image, 0x8200, [0xAA, 0x9D, 0, 0x80, 0x6C, 0xFC, 0xFF]);
        Put(image, 0xFFFC, [0x80, 0x80], 2);
        Put(image, 0x8080, [0x8D, 0x45, 0x80, 0x4C, 0x83, 0x80], 2);
        Put(image, 0xFFFC, [0x80, 0x80], 1);
        Put(image, 0x8080, [0x8D, 0x27, 0x80, 0x4C, 0x83, 0x80], 1);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var game = NromCartridge.FromINes(result.Games[0]);
        Assert.That(game.CharacterRom.Length, Is.EqualTo(16384));
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new MenuProgram().Bind(game));
        Assert.That(Video(console, 0), Is.EqualTo(40));
        console.Write(0x8044, 0);
        Assert.That(Video(console, 0), Is.EqualTo(32));
    }

    [Test]
    public void address_selected_program_banks_should_keep_the_fixed_upper_window_and_all_lower_choices()
    {
        // Arrange
        var source = Collection(11, [0x22, 0x42]);
        var image = Image(221, 32, 0);
        source.AsSpan(16, 16384).CopyTo(image.AsSpan(16));
        Put(image, 0xBFFC, [0, 0x81]);
        Put(image, 0x8103, [9]);
        Put(image, 0x8200, [0xAA, 0x9D, 0, 0x81, 0x8D, 0xF9, 0xFF, 0x6C, 0xFC, 0xFF]);
        foreach (var slot in new[] { 7, 11 })
        {
            Put(image, 0xFFFC, [0x80, 0xC0], slot);
            Put(image, 0xC080, [
                0xAD, 0, 0x80, 0x85, 2, 0x8D, 0xD2, 0xFF, 0xAD, 0, 0x80, 0x85, 3, 0x4C, 0x8D, 0xC0], slot);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var game = NromCartridge.FromINes(result.Games[0]);
        Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
        var console = DendyConsole.PowerOn(game);
        console.RunFrame(new MenuProgram().Bind(game));
        Assert.That(console.Peek(2), Is.EqualTo(18));
        Assert.That(console.Peek(3), Is.EqualTo(20));
        console.Write(0xC006, 0);
        Assert.That(console.Peek(0x8000), Is.EqualTo(28));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(15));
    }

    [Test]
    public void leftover_menu_patterns_should_leave_the_games_graphics_ram_writable()
    {
        // Arrange
        var image = WritableGraphicsMenu();
        Put(image, 0x810D, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [
            0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0xA9, 0x5A, 0x8D, 7, 0x20, 0x4C, 0x20, 0x81]);
        Put(image, 0x8080, [
            0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8,
            0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0xA9, 0xA5, 0x8D, 7, 0x20, 0x4C, 0x97, 0x80], 2);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var game = NromCartridge.FromINes(result.Games[0]);
        Assert.That(game.CharacterRom.IsEmpty, Is.True);
        var console = DendyConsole.PowerOn(game);
        var program = new MenuProgram().Bind(game);
        for (var frame = 0; frame < 12; frame++)
        {
            console.RunFrame(program);
        }
        Assert.That(Video(console, 0), Is.EqualTo(0xA5));
    }

    [Test]
    public void graphics_loaded_by_the_launcher_should_survive_the_transfer()
    {
        // Arrange
        var image = WritableGraphicsMenu();
        Put(image, 0x814D, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [
            0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0xA5, 0x10, 0x8D, 7, 0x20, 0x4C, 0xA0, 0x81]);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        var compiler = new MenuProgram();
        for (var index = 0; index < result.Games.Length; index++)
        {
            var game = NromCartridge.FromINes(result.Games[index]);
            var console = DendyConsole.PowerOn(game);
            console.RunFrame(compiler.Bind(game));
            Assert.That(Video(console, 0), Is.EqualTo(index));
        }
    }

    private byte[] WritableGraphicsMenu()
    {
        var source = Collection(11, [2, 1, 3]);
        var image = Image(241, 8, 0);
        source.AsSpan(16, 8 * 16384).CopyTo(image.AsSpan(16));
        Put(image, 0x8200, [0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF]);
        return image;
    }

    [Test]
    public void a_call_pattern_in_unreachable_data_should_not_add_graphics_banks_to_the_game()
    {
        // Arrange
        var source = Collection(11, [0x14, 0x0A]);
        var image = Image(288, 8, 8);
        source.AsSpan(16, 8 * 16384).CopyTo(image.AsSpan(16));
        Put(image, 0x8103, [6]);
        Put(image, 0x8200, [0xAA, 0x9D, 0, 0x80, 0x6C, 0xFC, 0xFF]);
        Put(image, 0x8800, [0x20, 0, 0x89], 2);
        Put(image, 0x8900, [0x8D, 0x17, 0x80, 0x60], 2);
        Put(image, 0x8080, [0x8D, 0x0B, 0x80, 0x4C, 0x83, 0x80], 1);
        Put(image, 0x8800, [0x20, 0, 0x89], 1);
        Put(image, 0x8900, [0x8D, 0x0F, 0x80, 0x60], 1);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var first = NromCartridge.FromINes(result.Games[0]);
        Assert.That(first.MapperNumber, Is.Zero);
        Assert.That(first.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(first.CharacterRom.Span[0], Is.EqualTo(32));
        var second = NromCartridge.FromINes(result.Games[1]);
        Assert.That(second.CharacterRom.Length, Is.EqualTo(16384));
        var console = DendyConsole.PowerOn(second);
        console.RunFrame(new MenuProgram().Bind(second));
        Assert.That(Video(console, 0), Is.EqualTo(24));
    }

    [Test]
    public void unobserved_store_aliases_should_not_expand_the_selected_graphics_window()
    {
        // Arrange
        var source = Collection(11, [0x14, 0x0A]);
        var image = Image(288, 8, 8);
        source.AsSpan(16, 8 * 16384).CopyTo(image.AsSpan(16));
        Put(image, 0x8103, [6]);
        Put(image, 0x8200, [0xAA, 0x9D, 0, 0xF0, 0x6C, 0xFC, 0xFF]);
        Put(image, 0x8080, [0xA9, 0, 0xF0, 3, 0x8D, 0x17, 0x80, 0x4C, 0x87, 0x80], 2);
        Put(image, 0x8080, [
            0xA0, 230, 0xA2, 0, 0xCA, 0xD0, 0xFD, 0x88, 0xD0, 0xF8,
            0x8D, 0x0B, 0xF0, 0x4C, 0x8D, 0x80], 1);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var first = NromCartridge.FromINes(result.Games[0]);
        Assert.That(first.MapperNumber, Is.Zero);
        Assert.That(first.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(first.CharacterRom.Span[0], Is.EqualTo(32));
        var second = NromCartridge.FromINes(result.Games[1]);
        Assert.That(second.CharacterRom.Length, Is.EqualTo(16384));
        var console = DendyConsole.PowerOn(second);
        var program = new MenuProgram().Bind(second);
        for (var frame = 0; frame < 12; frame++)
        {
            console.RunFrame(program);
        }
        Assert.That(Video(console, 0), Is.EqualTo(24));
    }

    [Test]
    public void a_one_time_cursor_flag_should_not_add_an_extra_game_when_the_list_wraps()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8165, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [0xA9, 7, 0x85, 0x14, 0x4C, 0x20, 0x81]);
        ClearNavigationFlag(image);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[0], 2, 3, 0x5A);
        CheckGame(result.Games[2], 3, 1, 0x58);
    }

    [Test]
    public void two_routes_to_the_same_row_should_require_matching_launch_images_and_successors()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8156, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [
            0xA5, 0x11, 0x29, 0x80, 0xF0, 6, 0xA9, 1, 0x85, 0x14, 0x85, 0x10, 0x4C, 0x20, 0x81]);
        Put(image, 0x8165, [0x4C, 0x10, 0x85]);
        Put(image, 0x8510, [0xA9, 0, 0x85, 0x14, 0x4C, 0x20, 0x81]);
        ClearNavigationFlag(image);

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(3));
        CheckGame(result.Games[1], 1, 2, 0x5B);
    }

    [Test]
    public void a_wrapped_row_with_different_launch_ram_should_remain_ambiguous()
    {
        // Arrange
        var image = Collection(11, [0x32, 0x21, 0x13]);
        Put(image, 0x8165, [0x4C, 0, 0x85]);
        Put(image, 0x8500, [0xA9, 7, 0x85, 0x14, 0x4C, 0x20, 0x81]);
        Put(image, 0x814D, [0x4C, 0x20, 0x85]);
        Put(image, 0x8520, [0xA5, 0x14, 0x4C, 0xA0, 0x81]);
        var cartridge = NromCartridge.FromINes(image);
        var session = new MenuSession(cartridge, new MenuProgram().Bind(cartridge), false);

        // Act
        Action explore = () => new ControllerMenu(session).Explore();

        // Assert
        Assert.That(explore, Throws.TypeOf<InvalidDataException>());
        Assert.That(session.Handoffs, Is.GreaterThan(3));
    }

    private void ClearNavigationFlag(byte[] image)
    {
        Put(image, 0x814D, [0x4C, 0x20, 0x85]);
        Put(image, 0x8520, [0xA5, 0x14, 0xA9, 0, 0x85, 0x14, 0x4C, 0xA0, 0x81]);
    }

    [Test]
    public void a_graphics_copy_from_a_temporary_bank_should_seed_writable_ram_before_the_game_starts()
    {
        // Arrange
        var source = Collection(11, [0x22, 0x42]);
        var image = Image(221, 32, 0);
        source.AsSpan(16, 16384).CopyTo(image.AsSpan(16));
        Put(image, 0xBFFC, [0, 0x81]);
        byte[] loader = [
            0xAA, 0x9D, 0, 0x81, 0x8D, 0xF9, 0xFF,
            0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20, 0x85, 8, 0xA9, 0x80, 0x85, 9, 0xA0, 0, 0xA2, 32,
            0xB1, 8, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF8, 0xE6, 9, 0xCA, 0xD0, 0xF3,
            0x8D, 0xFC, 0xFF, 0x6C, 0xFC, 0xFF];
        Put(image, 0x8103, [(byte)(loader.Length - 1)]);
        Put(image, 0x8200, loader);
        foreach (var group in new[] { 4, 8 })
        {
            Put(image, 0xD400, [(byte)(group + 0xA0)], group);
            Put(image, 0xFFFC, [0x80, 0xC0], group + 3);
            Put(image, 0xC080, [0x8D, 0xD2, 0xFF, 0xAD, 0, 0x80, 0x85, 2, 0x4C, 0x88, 0xC0], group + 3);
        }

        // Act
        var result = new CartridgeSplitter().Inspect(image);

        // Assert
        Assert.That(result.FromController, Is.True, result.Reason);
        Assert.That(result.Games, Has.Length.EqualTo(2));
        var compiler = new MenuProgram();
        for (var index = 0; index < result.Games.Length; index++)
        {
            var game = NromCartridge.FromINes(result.Games[index]);
            Assert.That(game.CharacterRom.IsEmpty, Is.True);
            Assert.That(game.ProgramRom.Length, Is.EqualTo(131072));
            var console = DendyConsole.PowerOn(game);
            var program = compiler.Bind(game);
            for (var frame = 0; frame < 12; frame++)
            {
                console.RunFrame(program);
            }
            Assert.That(console.Peek(2), Is.EqualTo(20 + index * 16));
            Assert.That(Video(console, 0), Is.EqualTo(18 + index * 16));
            Assert.That(Video(console, 0x1400), Is.EqualTo(0xA4 + index * 4));
            Store(console, 0, 0xC5);
            Assert.That(Video(console, 0), Is.EqualTo(0xC5));
        }
    }

    private byte[] Collection(int mapper, byte[] choices)
    {
        var image = Image(mapper, 8, 4);
        Put(image, 0xFFFC, [0, 0x81]);
        Put(image, 0x8100, [
            0x78, 0xD8, 0xA2, 5, 0xBD, 0, 0x82, 0x9D, 0, 3, 0xCA, 0x10, 0xF7,
            0x4C, 0x20, 0x81]);
        Put(image, 0x8120, [
            0x2C, 2, 0x20, 0x10, 0xFB, 0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40,
            0xA2, 8, 0xAD, 0x16, 0x40, 0x4A, 0x66, 0x11, 0xCA, 0xD0, 0xF7,
            0xA5, 0x12, 0xA6, 0x11, 0x86, 0x12, 0xC9, 0, 0xF0, 3, 0x4C, 0x20, 0x81,
            0xA5, 0x11, 0x29, 8, 0xF0, 3, 0x4C, 0xA0, 0x81,
            0xA5, 0x11, 0x29, 0x20, 0xD0, 3, 0x4C, 0x20, 0x81,
            0xE6, 0x10, 0xA5, 0x10, 0xC9, (byte)choices.Length, 0x90, 4, 0xA9, 0, 0x85, 0x10,
            0x4C, 0x20, 0x81]);
        Put(image, 0x81A0, [
            0xA5, 0x10, 0x49, 0x5A, 0x85, 0x23, 0xA6, 0x10, 0xBD, 0xC0, 0x81, 0x4C, 0, 3]);
        Put(image, 0x81C0, choices);
        Put(image, 0x8200, [0x8D, 0xFF, 0x9F, 0x6C, 0xFC, 0xFF]);
        Put(image, 0x9FFF, [0xFF]);
        for (var bank = 1; bank <= 3; bank++)
        {
            Put(image, 0x8080, [0xA5, 0x23, 0x85, 2, 0xA9, (byte)bank, 0x85, 3, 0x4C, 0x88, 0x80], bank);
            Put(image, 0xFFFC, [0x80, 0x80], bank);
        }
        return image;
    }

    private void Put(byte[] image, int address, byte[] bytes, int bank = 0)
    {
        bytes.CopyTo(image, 16 + bank * 32768 + address - 0x8000);
    }

    private void CheckGame(byte[] image, int programBank, int characterBank, int selection)
    {
        var game = NromCartridge.FromINes(image);
        Assert.That(game.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(game.CharacterRom.Span[0], Is.EqualTo(characterBank * 8));
        var console = DendyConsole.PowerOn(game);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(game));
        console.RunFrame(program);
        Assert.That(console.Peek(2), Is.EqualTo(selection));
        Assert.That(console.Peek(3), Is.EqualTo(programBank));
    }
}
