using System.Buffers.Binary;
using NesRecompiler.Runtime;
using NesRecompiler.Splitting;

namespace NesRecompiler.Tests;

public sealed class GraphicsTableSplitTests : BoardFixture
{
    [Test]
    public void truncated_mapper_15_should_only_return_complete_program_groups()
    {
        // Arrange
        var image = Menu();
        var full = new CartridgeSplitter().Split(image);
        var truncated = image[..(16 + 8 * 16384)];

        // Act
        var games = new CartridgeSplitter().Split(truncated);
        Action shortUpper = () => new CartridgeSplitter().Split(image[..(16 + 6 * 16384 - 1)]);
        var shortGroup = new CartridgeSplitter().Split(image[..^1]);

        // Assert
        Assert.That(full, Has.Length.EqualTo(3));
        Assert.That(games, Is.EqualTo(full[..2]));
        Assert.That(shortGroup, Is.EqualTo(full[..2]));
        Assert.That(shortUpper, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void truncated_mapper_15_should_require_the_first_graphics_bank_and_all_transfers()
    {
        // Arrange
        var image = PatchedGraphicsMenu();
        image[16 + 0x5803] = 10;
        var full = new CartridgeSplitter().Split(image);
        var missingTransfer = image[..(16 + 10 * 16384)];
        image[16 + 0x5240] = 10;
        var missingBoth = image[..(16 + 10 * 16384)];

        // Act
        var games = new CartridgeSplitter().Split(missingTransfer);
        Action rejected = () => new CartridgeSplitter().Split(missingBoth);

        // Assert
        Assert.That(games, Is.EqualTo(full[..1]));
        Assert.That(rejected, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void truncated_mapper_15_should_reject_a_partial_menu_or_a_truncated_database_layout()
    {
        // Arrange
        var image = Menu();
        var layout = new CartridgeLayout(16, 16 * 16384, 0, 15, 0, 0, 0, 0);

        // Act
        Action partial = () => new CartridgeSplitter().Split(image[..(16 + 32767)]);
        Action invalid = () => new CartridgeSplitter().Split(image[..^1], layout);

        // Assert
        Assert.That(partial, Throws.TypeOf<InvalidDataException>());
        Assert.That(invalid, Throws.TypeOf<InvalidDataException>());
    }

    private byte[] Menu()
    {
        var image = Image(15, 16, 0);
        byte[] select = [0xA5, 9, 0x0A, 0xAA, 0xBD, 0, 0xD1, 0x85, 0, 0xBD, 1, 0xD1, 0x85, 1,
            0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 16, 0xD0, 0xF6, 0x60];
        select.CopyTo(image, 16 + 0x5000);
        select[6] = 0xD2;
        select[11] = 0xD2;
        select[19] = 0x30;
        select.CopyTo(image, 16 + 0x5020);
        byte[] start = [0xA5, 9, 0x0A, 0xAA, 0xBD, 0, 0xD3, 0x85, 0, 0xBD, 1, 0xD3, 0x85, 1,
            0xA2, 0, 0x8A, 0x9D, 0, 0x40, 0xE8, 0xE0, 0x15, 0xD0, 0xF8, 0x6C, 0, 0, 0x4C, 0, 4];
        start.CopyTo(image, 16 + 0x5040);
        new byte[] { 6, 0xD1, 14, 0xD1, 22, 0xD1,
            0xA9, 4, 0x8D, 0, 0x80, 0x4C, 0x80, 0x80,
            0xA9, 0x46, 0x8D, 3, 0x80, 0x4C, 0x40, 0xC0,
            0xA9, 8, 0x8D, 1, 0x80, 0x4C, 1, 0xC0 }.CopyTo(image, 16 + 0x5100);
        new byte[] { 6, 0xD2, 14, 0xD2, 22, 0xD2,
            0xA9, 3, 0x8D, 2, 0x80, 0x4C, 0x50, 4,
            0xA9, 0x83, 0x8D, 2, 0x80, 0x4C, 0x50, 4,
            0x4C, 0x80, 0xD0 }.CopyTo(image, 16 + 0x5200);
        new byte[] { 6, 0xD3, 14, 0xD3, 22, 0xD3,
            0x20, 0, 0xD4, 0xA9, 1, 0x4C, 0x5C, 0xD0,
            0x20, 0, 0xD4, 0xA9, 2, 0x4C, 0x5C, 0xD0,
            0x20, 0, 0xD4, 0xA9, 3, 0x4C, 0x5C, 0xD0 }.CopyTo(image, 16 + 0x5300);
        new byte[] { 0xA9, 0xA2, 0x8D, 0x91, 1, 0x60 }.CopyTo(image, 16 + 0x5400);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

    private byte[] PatchedGraphicsMenu()
    {
        var image = Menu();
        image.AsSpan(16 + 0x5000, 0x100).Clear();
        byte[] select = [0xA5, 9, 0xC9, 3, 0xB0, 15, 0x0A, 0xAA, 0xBD, 0, 0xD1, 0x85, 0, 0xBD, 1, 0xD1, 0x85, 1,
            0x4C, 0x26, 0xD0, 0xA5, 9, 0x38, 0xE9, 2, 0x0A, 0xAA, 0xBD, 4, 0xD1, 0x85, 0, 0xBD, 5, 0xD1, 0x85, 1];
        select.CopyTo(image, 16 + 0x5000);
        new byte[] { 0xA0, 0, 0xB1, 0, 0x99, 0, 4, 0xC8, 0xC0, 16, 0xD0, 0xF6, 0x4C, 0x60, 0xD0 }
            .CopyTo(image, 16 + 0x5026);
        foreach (var position in new[] { 10, 15, 30, 35 })
        {
            select[position] = 0xD3;
        }
        select[19] = 0xA6;
        select.CopyTo(image, 16 + 0x5080);
        new byte[] { 0x20, 0, 0xDD, 0x6C, 0, 0, 0x4C, 0, 4 }.CopyTo(image, 16 + 0x50A6);
        foreach (var offset in new[] { 0x530C, 0x5314, 0x531C })
        {
            image[16 + offset] = 0xAC;
        }
        byte[] graphics = [0xA9, 0xA9, 0x8D, 0x30, 4, 0xA6, 9, 0xBD, 0x40, 0xD2, 0xC9, 0x60,
            0xF0, 0x13, 0x8D, 0x31, 4, 0xA9, 0x8D, 0x8D, 0x32, 4, 0xA9, 2, 0x8D, 0x33, 4, 0xA9, 0x80,
            0x8D, 0x34, 4, 0x60, 0x8D, 0x30, 4, 0x60, 3, 0x83, 0x60];
        graphics.CopyTo(image, 16 + 0x5240 - 37);
        byte[] ranges = [0xA5, 0x0A, 0xC9, 0xFF, 0xF0, 32, 0xA5, 9, 0xC9, 1, 0x90, 26, 0xC9, 2, 0xB0, 8,
            0x38, 0xE9, 1, 0x85, 0x0B, 0x4C, 0x29, 0xD7, 0xA5, 9, 0xC9, 3, 0x90, 8, 0x38, 0xE9, 2, 0x85,
            0x0B, 0x4C, 0x29, 0xD7, 0x4C, 0x60, 0xD0, 0xA5, 0x0B, 0x0A, 0xAA, 0xBD, 0, 0xD8, 0x85, 0x22,
            0xBD, 1, 0xD8, 0x85, 0x23];
        ranges.CopyTo(image, 16 + 0x5700);
        new byte[] { 2, 0xD8, 0xFE, 3, 2, 0, 0, 0x80, 1, 0x80, 0xFC, 0xFF }.CopyTo(image, 16 + 0x5800);
        return image;
    }

    [Test]
    public void mapper_15_should_apply_the_selected_extra_graphics_transfers()
    {
        // Arrange
        var image = PatchedGraphicsMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(6));
        Assert.That(games[0].CharacterRom.Span[2], Is.Zero);
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(7));
        Assert.That(games[1].CharacterRom.Span[2], Is.EqualTo(6));
        Assert.That(games[2].CharacterRom.IsEmpty, Is.True);
    }

    [Test]
    public void mapper_15_should_reject_graphics_transfers_past_the_pattern_tables()
    {
        // Arrange
        var image = PatchedGraphicsMenu();
        image[16 + 0x5805] = 0x20;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_15_should_cut_the_two_graphics_halves_and_leave_a_switchable_group_with_chr_ram()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 0, 2 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 32768, 16384, 131072 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 8, 12, 16 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { true, false, true }));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(6));
        Assert.That(games[1].CharacterRom.Span[0], Is.EqualTo(7));
        Assert.That(games[2].CharacterRom.IsEmpty, Is.True);
        Assert.That(games[2].Submapper, Is.EqualTo(1));
    }

    [Test]
    public void mapper_15_should_reserve_program_ram_for_the_switchable_games_startup()
    {
        // Arrange
        var game = Games(Menu())[2];

        // Act
        var console = DendyConsole.PowerOn(game);

        // Assert
        Assert.That(game.ProgramRamSize, Is.EqualTo(8192));
        Assert.That(console.Peek(0x7000), Is.EqualTo(game.Trainer.Span[0]));
    }

    [Test]
    public void relocated_setup_should_use_the_dispatchers_stack_before_calling_a_routine_that_writes_above_it()
    {
        // Arrange
        var image = PatchedGraphicsMenu();
        new byte[] { 0xA2, 0xCB, 0x9A, 0x4C, 0, 0xD0 }.CopyTo(image, 16 + 0x4FE0);
        new byte[] { 0xA9, 0x62, 0x8D, 0xFD, 1, 0x60 }.CopyTo(image, 16 + 0x5400);
        var game = Games(image)[0];
        var console = DendyConsole.PowerOn(game);
        var program = new MenuProgram().Bind(game);

        // Act
        for (var step = 0; step < 32 && console.Cpu.ProgramCounter != 0x8080; step++)
        {
            program.Step(console.Cpu);
        }

        // Assert
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8080));
        Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xCB));
        Assert.That(console.Peek(0x01FD), Is.EqualTo(0x62));
    }

    [Test]
    public void unrelated_stack_setup_should_leave_the_selected_images_unchanged()
    {
        // Arrange
        var image = Menu();
        var original = new CartridgeSplitter().Split(image);
        new byte[] { 0xA2, 0xD1, 0x9A, 0x4C, 0x20, 0xD0 }.CopyTo(image, 16 + 0x4FE0);

        // Act
        var games = new CartridgeSplitter().Split(image);

        // Assert
        Assert.That(games, Is.EqualTo(original));
    }

    [Test]
    public void mapper_15_should_relocate_the_selected_initialization_and_its_local_call()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.All.EqualTo(0x7000));
        var code = games[1].Trainer.Span;
        var call = code.IndexOf((byte)0x20);
        var target = BinaryPrimitives.ReadUInt16LittleEndian(code[(call + 1)..]) - 0x7000;
        Assert.That(code.Slice(target, 6).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0xA2, 0x8D, 0x91, 1, 0x60 }));
        Assert.That(code.Slice(call + 3, 2).ToArray(), Is.EqualTo(new byte[] { 0xA9, 2 }));
        Assert.That(code.IndexOf(new byte[] { 0x4C, 0x40, 0xC0 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0x8D, 1, 0x80, 0x4C, 1, 0xC0 }),
            Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void mapper_15_should_keep_variants_that_select_the_same_prg_and_graphics_with_different_setup()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x5102] = 6;
        image[16 + 0x5202] = 6;

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[0].ProgramRom.ToArray(), Is.EqualTo(games[1].ProgramRom.ToArray()));
        Assert.That(games[0].CharacterRom.ToArray(), Is.EqualTo(games[1].CharacterRom.ToArray()));
        Assert.That(games[0].Trainer.ToArray(), Is.Not.EqualTo(games[1].Trainer.ToArray()));
    }

    [Test]
    public void mapper_15_should_relocate_bounded_data_read_from_the_menu_by_the_startup_routine()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA2, 0, 0xBD, 0, 0xD6, 0x9D, 0x80, 1, 0xE8, 0xE0, 3, 0xD0, 0xF5, 0x60 }
            .CopyTo(image, 16 + 0x5400);
        new byte[] { 0xA9, 0x7A, 0x60 }.CopyTo(image, 16 + 0x5600);

        // Act
        var code = Games(image)[0].Trainer.Span;

        // Assert
        var load = code.IndexOf((byte)0xBD);
        var data = BinaryPrimitives.ReadUInt16LittleEndian(code[(load + 1)..]) - 0x7000;
        Assert.That(code.Slice(data, 3).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x7A, 0x60 }));
    }

    [Test]
    public void mapper_15_should_relocate_indirect_data_ending_in_a_sentinel()
    {
        // Arrange
        var image = Menu();
        new byte[] { 0xA2, 0, 0xBD, 0, 0xD6, 0x85, 0, 0xBD, 1, 0xD6, 0x85, 1, 0xA0, 0, 0xB1, 0, 0x99,
            0x40, 1, 0xC8, 0xC9, 0xFF, 0xD0, 0xF6, 0x60 }.CopyTo(image, 16 + 0x5400);
        new byte[] { 0x10, 0xD6 }.CopyTo(image, 16 + 0x5600);
        new byte[] { 0xA9, 0x7A, 0x60, 0xFF }.CopyTo(image, 16 + 0x5610);

        // Act
        var code = Games(image)[0].Trainer.Span;

        // Assert
        var load = code.IndexOf((byte)0xBD);
        var pointer = BinaryPrimitives.ReadUInt16LittleEndian(code[(load + 1)..]) - 0x7000;
        var data = BinaryPrimitives.ReadUInt16LittleEndian(code[pointer..]) - 0x7000;
        Assert.That(code.Slice(data, 4).ToArray(), Is.EqualTo(new byte[] { 0xA9, 0x7A, 0x60, 0xFF }));
    }

    [Test]
    public void mapper_15_should_reject_a_setup_pointer_outside_the_menu()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x5303] = 0x40;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }

    [Test]
    public void mapper_15_should_reject_an_incomplete_graphics_mapping()
    {
        // Arrange
        var image = Menu();
        image[16 + 0x5209] = 3;

        // Act
        Action split = () => Games(image);

        // Assert
        Assert.That(split, Throws.TypeOf<InvalidDataException>());
    }
}
