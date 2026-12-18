using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CategorySplitTests : BoardFixture
{
    private byte[] Direct()
    {
        var image = Image(225, 8, 8);
        byte[] controls = [0xA5, 0x33, 0xA0, 1, 0xA6, 0x32, 0xE0, 2, 0xF0, 2, 0xA0, 2, 0xC9, 0, 0xD0, 2, 0x84, 0x33];
        controls.CopyTo(image, 16 + 0x210);
        byte[] select = [0xA5, 0x32, 0xC9, 1, 0xD0, 10, 0xA9, 0, 0x85, 0, 0xA9, 0xC9, 0x85, 1, 0xD0, 8,
            0xA9, 0x20, 0x85, 0, 0xA9, 0xC9, 0x85, 1];
        select.CopyTo(image, 16 + 0x600 - select.Length);
        byte[] launch = [0xA6, 0x33, 0xF0, 16, 0x18, 0xA9, 16, 0x65, 0, 0x85, 0, 0xA9, 0, 0x65, 1, 0x85, 1,
            0xCA, 0x10, 0xEE, 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 16, 0x90, 0xF6];
        launch.CopyTo(image, 16 + 0x600);
        new byte[] { 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88 }.CopyTo(image, 16 + 0x900);
        new byte[] { 0x8D, 0x47, 0xB1, 0x4C, 0x10, 0xCA }.CopyTo(image, 16 + 0x910);
        new byte[] { 0x8D, 3, 0x91, 0x4C, 0x34, 0x80 }.CopyTo(image, 16 + 0x920);
        new byte[] { 0x8D, 0, 0x80, 0x4C, 0, 0xAC }.CopyTo(image, 16 + 0x930);
        return image;
    }

    private byte[] Indirect()
    {
        var image = Direct();
        byte[] select = [0x20, 0, 0xD0, 0x4C, 0x14, 0xC6];
        select.CopyTo(image, 16 + 0x600 - select.Length);
        byte[] lookup = [0xA4, 0x32, 0xB9, 0x3F, 0xD0, 0x85, 3, 0xB9, 0x41, 0xD0, 0x85, 2,
            0xA5, 0x33, 0x0A, 0xA8, 0xB1, 2, 0x85, 0, 0xC8, 0xB1, 2, 0x85, 1, 0x60];
        lookup.CopyTo(image, 16 + 0x1000);
        new byte[] { 0xC8, 0xC8, 0, 4 }.CopyTo(image, 16 + 0x1040);
        new byte[] { 0x20, 0xC9, 0, 0xC9, 0x10, 0xC9, 0x30, 0xC9 }.CopyTo(image, 16 + 0x800);
        byte[] limits = [0xA9, 1, 0x8D, 0xF1, 0x5F, 0xAD, 0xF1, 0x5F, 0x29, 15, 0xA8,
            0xB9, 0x80, 0xC2, 0x85, 0, 0xB9, 0x82, 0xC2, 0x85, 1];
        limits.CopyTo(image, 16 + 0x260);
        new byte[] { 2, 2, 2, 1 }.CopyTo(image, 16 + 0x280);
        return image;
    }

    private NromCartridge[] Split(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    [Test]
    public void mapper_225_should_bound_each_category_and_map_both_prg_sizes_and_chr()
    {
        // Arrange
        var image = Direct();

        // Act
        var games = Split(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8820, 0xCA10, 0x8034 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384, 16384 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 4, 10, 8 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 40, 56, 24 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
    }

    [Test]
    public void mapper_225_should_follow_the_active_indexed_routines_instead_of_unused_inline_records()
    {
        // Arrange
        var image = Indirect();

        // Act
        var games = Split(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8034, 0x8820, 0xCA10 }));
    }

    [Test]
    public void mapper_225_should_use_the_cursor_limit_when_the_last_group_is_stored_separately()
    {
        // Arrange
        var image = Indirect();
        image[16 + 0x1041] = 0xD8;
        new byte[] { 0x10, 0xC9 }.CopyTo(image, 16 + 0x1804);
        new byte[] { 0xCA, 0x86, 0x32, 0xE0, 1, 0xD0, 4, 0xA0, 2, 0xD0, 2, 0xA0, 3, 0x88, 0x84, 0x33 }
            .CopyTo(image, 16 + 0x300);

        // Act
        var games = Split(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x8034, 0x8820, 0xCA10 }));
    }

    [Test]
    public void mapper_225_should_reject_a_pointer_outside_the_menu()
    {
        // Arrange
        var image = Indirect();
        image[16 + 0x803] = 0x7F;

        // Act
        Action split = () => Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_225_should_keep_distinct_startup_values_for_games_sharing_banks()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0xA4, 0x33, 0xD0, 0x1B, 0xA6, 0x32, 0xE0, 1, 0xD0, 8, 0xA2, 2, 0x86, 0x32, 0xA0, 1 }
            .CopyTo(image, 16 + 0x210);
        for (var index = 0; index < 3; index++)
        {
            new byte[] { 0x8D, 0x85, 0x80, 0xA9, (byte)(index + 5), 0x85, 0x14, 0x4C, 0x20, 0x88 }
                .CopyTo(image, 16 + 0x900 + 16 * index);
        }

        // Act
        var games = Split(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games.Select(game => game.ResetVector), Is.All.EqualTo(0x7000));
        Assert.That(games.Select(game => game.Trainer.Span[1]), Is.EqualTo(new[] { 5, 6, 7 }));
        Assert.That(games[2].Trainer.Span[..7].ToArray(), Is.EqualTo(new byte[] { 0xA9, 7, 0x85, 0x14, 0x4C, 0x20, 0x88 }));
    }

    [Test]
    public void mapper_225_should_keep_a_copied_graphics_switch_routine_and_its_other_chr_bank()
    {
        // Arrange
        var image = Direct();
        byte[] copy = [0xA2, 0, 0xBD, 0, 0xCE, 0x9D, 0x70, 1, 0xE8, 0xE0, 7, 0x90, 0xF5];
        copy.CopyTo(image, 16 + 0x600 - 24 - copy.Length);
        byte[] routine = [0x8D, 0x84, 0x80, 0x8D, 0x85, 0x80, 0x60];
        routine.CopyTo(image, 16 + 0xE00);
        new byte[] { 0x20, 0x70, 1, 0x60 }.CopyTo(image, 16 + 32768 + 0x820);

        // Act
        var games = Split(image);
        var game = games[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(225));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(16384));
        Assert.That(game.CharacterRom.Span[0], Is.EqualTo(32));
        Assert.That(game.CharacterRom.Span[8192], Is.EqualTo(40));
        Assert.That(game.Trainer.Span.IndexOf(routine), Is.GreaterThan(0));
        Assert.That(game.Trainer.Span.IndexOf(new byte[] { 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.IsEmpty, Is.True);
    }

    [Test]
    public void mapper_225_should_keep_graphics_banks_selected_by_the_game_itself()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0x20, 0x30, 0x88, 0x4C, 0x23, 0x88, 0x8D, 0x81, 0x80 }
            .CopyTo(image, 16 + 32768 + 0x820);
        new byte[] { 0x8D, 0x84, 0x80, 0x8D, 0x87, 0x80, 0x8D, 0x86, 0x80, 0x60 }
            .CopyTo(image, 16 + 32768 + 0x830);

        // Act
        var game = Split(image)[0];
        var console = DendyConsole.PowerOn(game);
        console.Write(0x8085, 0);
        var initial = Video(console, 0);
        console.Write(0x8084, 0);
        var second = Video(console, 0);
        console.Write(0x8087, 0);
        var third = Video(console, 0);
        console.Write(0x8086, 0);

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(225));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(4 * 8192));
        Assert.That(game.Trainer.Span[..6].ToArray(), Is.EqualTo(new byte[] { 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88 }));
        Assert.That(new[] { initial, second, third, Video(console, 0) }, Is.EqualTo(new[] { 40, 32, 56, 48 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 2, 3 }));
    }

    [Test]
    public void mapper_225_should_preserve_variant_initialization_alongside_program_graphics_writes()
    {
        // Arrange
        var image = Direct();
        byte[] startup = [0xA9, 6, 0x8D, 0xF0, 0x5F, 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88];
        startup.CopyTo(image, 16 + 0x900);
        new byte[] { 0xF0, 1, 0x60, 0x8D, 0x84, 0x80, 0x60 }.CopyTo(image, 16 + 32768 + 0x820);

        // Act
        var game = Split(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(225));
        Assert.That(game.Trainer.Span[..startup.Length].ToArray(), Is.EqualTo(startup));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(2 * 8192));
        Assert.That(game.CharacterRom.Span[0], Is.EqualTo(32));
        Assert.That(game.CharacterRom.Span[8192], Is.EqualTo(40));
    }

    [Test]
    public void mapper_225_should_ignore_unreachable_and_different_program_bank_writes()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0x8D, 0x06, 0x81, 0x60, 0x8D, 0x84, 0x80 }.CopyTo(image, 16 + 32768 + 0x820);

        // Act
        var game = Split(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.Zero);
        Assert.That(game.ResetVector, Is.EqualTo(0x8820));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(game.Trainer.IsEmpty, Is.True);
    }

    [Test]
    public void mapper_225_should_keep_called_bank_helpers_behind_indirect_dispatch()
    {
        // Arrange
        var image = Direct();
        var program = 16 + 32768;
        new byte[] { 0x8D, 0x84, 0x80, 0x6C, 0, 2 }.CopyTo(image, program + 0x820);
        new byte[] { 0x20, 0x70, 0x88, 0x20, 0x80, 0x88, 0x60 }.CopyTo(image, program + 0x860);
        new byte[] { 0x8D, 0x87, 0x80, 0x60 }.CopyTo(image, program + 0x870);
        new byte[] { 0x8D, 0x86, 0x80, 0x60 }.CopyTo(image, program + 0x880);

        // Act
        var game = Split(image)[0];

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(225));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(4 * 8192));
        Assert.That(game.CharacterRom.Span[16384], Is.EqualTo(48));
        Assert.That(game.CharacterRom.Span[24576], Is.EqualTo(56));
    }

    [Test]
    public void mapper_225_should_ignore_writes_to_another_selector_with_mirrored_rom()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0x8D, 0x86, 0x82, 0x60 }.CopyTo(image, 16 + 32768 + 0x820);

        // Act
        var game = Split(image)[0];

        // Assert
        Assert.That(game.CharacterRom.Length, Is.EqualTo(8192));
        Assert.That(game.MapperNumber, Is.Zero);
    }

    [Test]
    public void mapper_225_should_move_the_called_ram_copy_and_its_data_into_the_selected_image()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0x20, 0x50, 0xCC, 0xA9, 0x13, 0x85, 4, 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88 }
            .CopyTo(image, 16 + 0x900);
        new byte[] { 0xA0, 0, 0xB9, 0x90, 0xCC, 0x99, 0x40, 1, 0xC8, 0xC0, 3, 0x90, 0xF5, 0xA9, 5, 0x60 }
            .CopyTo(image, 16 + 0xC50);
        new byte[] { 0xA9, 0x42, 0x60 }.CopyTo(image, 16 + 0xC90);

        // Act
        var game = Split(image)[0];

        // Assert
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        var trainer = game.Trainer.Span;
        var routine = trainer[1] + (trainer[2] << 8) - 0x7000;
        var data = trainer[routine + 3] + (trainer[routine + 4] << 8) - 0x7000;
        Assert.That(trainer.Slice(data, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x42, 0x60 }));
        Assert.That(trainer[7..10].ToArray(), Is.EqualTo(new byte[] { 0x4C, 0x20, 0x88 }));
    }

    [Test]
    public void mapper_225_should_reject_an_unterminated_startup_copy()
    {
        // Arrange
        var image = Direct();
        new byte[] { 0x20, 0, 0xCC, 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88 }.CopyTo(image, 16 + 0x900);
        new byte[] { 0xA0, 0, 0xB9, 0, 0xCF, 0x99, 0x40, 1, 0xC9, 0x60, 0xF0, 3, 0xC8, 0xD0, 0xF3, 0x60 }
            .CopyTo(image, 16 + 0xC00);

        // Act
        Action split = () => Split(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_225_should_keep_the_nibble_registers_for_a_launcher_that_selects_a_variant()
    {
        // Arrange
        var image = Direct();
        byte[] code = [0xA9, 6, 0x8D, 0xF0, 0x5F, 0x8D, 0x85, 0x80, 0x4C, 0x20, 0x88];
        code.CopyTo(image, 16 + 0x900);

        // Act
        var child = new CartridgeSplitter().Split(image)[0];
        var game = NromCartridge.FromINes(child);

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(225));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(32768));
        Assert.That(game.Trainer.Span[..code.Length].ToArray(), Is.EqualTo(code));
        Assert.That(new CartridgeSplitter().Split(child), Is.Empty);
    }

    [Test]
    public void mapper_225_should_skip_the_disconnected_prg_line_when_only_chr_uses_the_full_address_range()
    {
        // Arrange
        var console = Start(225, 64, 128);

        // Act
        console.Write(0xD84A, 0);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(98));
        Assert.That(Bank(console, 0xC000), Is.EqualTo(98));
        Assert.That(Video(console, 0), Is.EqualTo(80));
    }
}
