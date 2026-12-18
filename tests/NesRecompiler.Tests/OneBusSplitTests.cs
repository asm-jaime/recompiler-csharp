using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OneBusSplitTests : BoardFixture
{
    private const int Fixed = 16 + 31 * 16384;
    private const int Lower = Fixed - 16384;

    [Test]
    public void one_bus_should_follow_pointers_to_separate_program_and_graphics_groups()
    {
        // Arrange
        var image = PointerMenu();
        image[7] |= 3;
        image[13] = 6;
        var layout = new CartridgeLayout(0, image.Length - 16, 0, 256, 0, 0, 0, 0);

        // Act
        var games = Games(image);
        var headerless = new CartridgeSplitter().Split(image.AsSpan(16), layout);

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 256, 256, 256 }));
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 262144, 16384, 32768 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 262144, 8192, 32768 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[1]), Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[1]), Is.EqualTo(new[] { 8, 9, 10 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true, true }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x7000, 0x7000 }));
        Assert.That(headerless.Select(game => NromCartridge.FromINes(game).ImageSha256),
            Is.EqualTo(games.Select(game => game.ImageSha256)));
    }

    [Test]
    public void one_bus_should_require_matching_cursor_count_pointers_and_bank_transfer()
    {
        // Arrange
        var image = PointerMenu();
        var cursor = image.ToArray();
        cursor[Fixed + 0x962] = 4;
        var table = image.ToArray();
        table[Lower + 0x102 + 1] = 0x40;
        var transfer = image.ToArray();
        transfer[Lower + 0xAF] = 0;
        var single = Image(256, 256, 0);

        // Act
        var original = Games(image);
        var other = new[] { cursor, table, transfer, single }.Select(Games).ToArray();

        // Assert
        Assert.That(original, Has.Length.EqualTo(3));
        Assert.That(other.All(games => games.Length == 0), Is.True);
    }

    [Test]
    public void one_bus_should_preserve_ram_arguments_and_fold_identical_indexed_selections()
    {
        // Arrange
        var image = IndexedMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 16384, 32768, 32768 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[1]), Is.EqualTo(new[] { 2, 3, 3 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[1]), Is.EqualTo(new[] { 9, 10, 10 }));
        Assert.That(games[1].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 5, 0x8D, 0x20, 7 }));
        Assert.That(games[2].Trainer.Span[..5].ToArray(), Is.EqualTo(new byte[] { 0xA9, 8, 0x8D, 0x20, 7 }));
        Assert.That(games[1].ImageSha256, Is.Not.EqualTo(games[2].ImageSha256));
    }

    [Test]
    public void one_bus_should_reject_a_broken_row_or_incomplete_register_directory()
    {
        // Arrange
        var image = IndexedMenu();
        var malformed = image.ToArray();
        malformed[Fixed + 0x1800 + 6] = 6;
        var unrelated = image.ToArray();
        unrelated[Fixed + 0x2FB5] = 0xFF;

        // Act
        var valid = Games(image);
        var broken = Games(malformed);
        var unknown = Games(unrelated);

        // Assert
        Assert.That(valid, Has.Length.EqualTo(3));
        Assert.That(broken, Is.Empty);
        Assert.That(unknown, Is.Empty);
    }

    [Test]
    public void one_bus_should_keep_the_copied_graphics_service_in_the_selected_game()
    {
        // Arrange
        var image = PointerMenu();
        image[Lower + 0x124] = 0x60;
        byte[] copy = [0xA2, 0, 0xBD, 0x70, 0x81, 0x9D, 0x80, 1, 0xE8, 0xE0, 7, 0x90, 0xF5, 0x60];
        copy.CopyTo(image, Lower + 0x160);
        byte[] service = [0x0A, 0x0A, 0x0A, 0x8D, 0x16, 0x20, 0x60];
        service.CopyTo(image, Lower + 0x170);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[2].Trainer.Span.IndexOf(service), Is.GreaterThan(0));
        Assert.That(games[2].Trainer.Span.Slice(5, 3).ToArray(), Is.EqualTo(new byte[] { 0x9D, 0x80, 1 }));
        Assert.That(games[1].Trainer.Span.IndexOf(service), Is.EqualTo(-1));
    }

    [Test]
    public void one_bus_should_restore_the_indexed_entry_and_the_selected_ram_service()
    {
        // Arrange
        var image = IndexedMenu();
        byte[] redirect = [0xAD, 0x87, 4, 0xC9, 0, 0xD0, 15, 0xA9, 0x4C, 0x8D, 0x47, 4,
            0xA9, 0x10, 0x8D, 0x48, 4, 0xA9, 0x84, 0x8D, 0x49, 4, 0x60];
        redirect.CopyTo(image, Fixed + 0x26C0);
        byte[] select = [0x48, 0xA2, 5, 0xBD, 0x40, 0xDC, 0x9D, 0x80, 1, 0xCA, 0x10, 0xF7, 0x68,
            0xAA, 0xA9, 0xDD, 0x48, 0xBD, 0x70, 0xDC, 0x48, 0x60];
        select.CopyTo(image, Fixed + 0x1C10);
        new byte[] { 0xA9, 0, 0x8D, 5, 7, 0x60 }.CopyTo(image, Fixed + 0x1C40);
        new byte[] { 0x10, 0xDC }.CopyTo(image, Fixed + 0x1808);
        image[Fixed + 0x1C75] = 0x1F;
        image[Fixed + 0x1C78] = 0x2F;
        new byte[] { 0xA9, 17, 0x8D, 0x81, 1, 0x60 }.CopyTo(image, Fixed + 0x1D20);
        new byte[] { 0xA9, 21, 0x8D, 0x81, 1, 0x60 }.CopyTo(image, Fixed + 0x1D30);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x10, 0x84 }), Is.GreaterThan(0));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0xA9, 17, 0x8D, 5, 7, 0x60 }), Is.GreaterThan(0));
        Assert.That(games[2].Trainer.Span.IndexOf(new byte[] { 0xA9, 21, 0x8D, 5, 7, 0x60 }), Is.GreaterThan(0));
    }

    [Test]
    public void one_bus_should_follow_the_pair_menu_and_remove_the_other_program_from_the_large_game()
    {
        // Arrange
        var image = Image(256, 128, 0);
        image[Fixed + 0x3FFC] = 0;
        image[Fixed + 0x3FFD] = 0xFF;
        byte[] redirect = [0xA2, 0, 0xBD, 0x10, 0xFF, 0x9D, 0, 1, 0xE8, 0xE0, 0x60, 0xD0, 0xF5, 0x4C, 0, 1];
        redirect.CopyTo(image, Fixed + 0x3F00);
        byte[] menu = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA9, 0, 0x8D, 0, 0x41, 0xA9, 0, 0x8D,
            0x18, 0x20, 0xA9, 0xCE, 0x8D, 0x1A, 0x20, 0xA9, 5, 0x8D, 11, 0x41, 0xA9, 26, 0x8D, 9, 0x41,
            0xA9, 27, 0x8D, 10, 0x41, 0x6C, 0xFC, 0xFF];
        menu.CopyTo(image, Fixed + 0x3F10);
        var page = 16 + 13 * 16384;
        byte[] choose = [0xAD, 1, 7, 0xF0, 4, 0x20, 0, 0xC5, 0x60, 0x20, 0, 0xC4, 0x60];
        choose.CopyTo(image, page + 0x390);
        byte[] start = [0xA9, 0xC0, 0x8D, 0x17, 0x40, 0x8D, 3, 0x41, 0xA2, 0, 0xBD, 0x19,
            0xC4, 0x9D, 0, 3, 0xE8, 0xE0, 0x70, 0xD0, 0xF5, 0x4C, 0, 3, 0x60];
        start.CopyTo(image, page + 0x400);
        start[12] = 0xC5;
        start.CopyTo(image, page + 0x500);
        start[11] = 0x49;
        start[12] = 0xFC;
        for (var chip = 0; chip < 4; chip++)
        {
            start.CopyTo(image, Fixed + 0x3C30 + 524288 * chip);
        }
        byte[] first = [.. menu[..18], 0xA9, 0, 0x8D, 0x1A, 0x20, 0xA9, 1, 0x8D, 11, 0x41, 0xA9, 62,
            0x8D, 9, 0x41, 0xA9, 63, 0x8D, 10, 0x41, 0x4C, 0x30, 0xFC];
        first.CopyTo(image, page + 0x419);
        byte[] second = [.. menu[..18], 0xA9, 0xC6, 0x8D, 0x1A, 0x20, 0xA9, 5, 0x8D, 11, 0x41, 0xA9, 22,
            0x8D, 7, 0x41, 0xA9, 23, 0x8D, 8, 0x41, 0xA9, 22, 0x8D, 9, 0x41, 0xA9, 23, 0x8D, 10, 0x41,
            0x4C, 0x13, 0xF2];
        second.CopyTo(image, page + 0x519);
        Selection(image, 22, 2, 192, 2);

        // Act
        var games = Games(image);
        image[page + 0x500] = 0;
        var broken = Games(image);

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Length), Is.EqualTo(new[] { 2097152, 16384 }));
        Assert.That(games.Select(game => game.CharacterRom.Length), Is.EqualTo(new[] { 262144, 8192 }));
        Assert.That(games[0].ProgramRom.Span[22 * 8192 + 1], Is.Zero);
        Assert.That(games[0].ProgramRom.Span[126 * 8192], Is.EqualTo(126));
        Assert.That(games[0].CharacterRom.Span[22 * 8192 + 1], Is.Zero);
        Assert.That(games[1].ProgramRom.Span[1], Is.EqualTo(2));
        Assert.That(games[1].CharacterRom.Span[1], Is.EqualTo(9));
        Assert.That(games[1].Trainer.Span.IndexOf(new byte[] { 0x4C, 0x13, 0xF2 }), Is.GreaterThan(0));
        Assert.That(broken, Is.Empty);
    }

    [Test]
    public void one_bus_should_retain_the_return_path_through_a_shared_program_window()
    {
        // Arrange
        var image = IndexedMenu();
        var own = 16 + 0x124 * 8192;
        var other = 16 + 0x130 * 8192;
        byte[] swap = [0xA9, 0x32, 0x8D, 9, 0x41, 0xA9, 0x33, 0x8D, 10, 0x41];
        byte[] restore = [0xA9, 0x26, 0x8D, 9, 0x41, 0xA9, 0x27, 0x8D, 10, 0x41];
        swap.CopyTo(image, own + 0x400);
        swap.CopyTo(image, other + 0x400);
        new byte[] { 0x4C, 0x30, 0xC1 }.CopyTo(image, other + 0x40A);
        new byte[] { 0xA9, 0xC4, 0x48, 0xA9, 0x18, 0x48 }.CopyTo(image, other + 0x4130);
        restore.CopyTo(image, own + 0x4136);
        restore.CopyTo(image, other + 0x4136);
        image[own + 0x4140] = 0x60;
        image[other + 0x320] = 0xAD;

        // Act
        var games = Games(image);
        var game = games[1];
        var console = DendyConsole.PowerOn(game);
        console.Write(0x410B, 0x44);
        console.Write(0x4107, 0x24);
        console.Write(0x4108, 0x25);
        console.Write(0x4109, 0x32);
        console.Write(0x410A, 0x33);
        var jump = console.Peek(0x840A);
        var code = console.Peek(0xC130);
        var excluded = console.Peek(0x8320);
        console.Write(0x4109, 0x26);
        console.Write(0x410A, 0x27);

        // Assert
        Assert.That(game.ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(jump, Is.EqualTo(0x4C));
        Assert.That(code, Is.EqualTo(0xA9));
        Assert.That(excluded, Is.Zero);
        Assert.That(console.Peek(0xC140), Is.EqualTo(0x60));
    }

    [Test]
    public void one_bus_should_follow_paired_indirect_stores_and_only_the_called_service()
    {
        // Arrange
        var image = IndexedMenu();
        var own = 16 + 0x124 * 8192;
        var other = 16 + 0x134 * 8192;
        byte[] swap = [0xA9, 0x36, 0x91, 0xC9, 0xA9, 0x37, 0x91, 0xCB];
        byte[] restore = [0xA9, 0x26, 0x91, 0xC9, 0xA9, 0x27, 0x91, 0xCB];
        swap.CopyTo(image, own + 0x480);
        swap.CopyTo(image, other + 0x480);
        new byte[] { 0x20, 0x30, 0xC1 }.CopyTo(image, other + 0x488);
        new byte[] { 0xA9, 0x60, 0x85, 0xED, 0x60, 0xAA }.CopyTo(image, other + 0x4130);
        restore.CopyTo(image, own + 0x48B);
        restore.CopyTo(image, other + 0x48B);
        image[own + 0x493] = 0x60;

        // Act
        var games = Games(image);
        var game = games[1];
        image[other + 0x48C] = 0;
        var unrelated = Games(image)[1];

        // Assert
        Assert.That(game.ProgramRom.Length, Is.EqualTo(262144));
        Assert.That(game.ProgramRom.Span.Slice(5 * 32768 + 0x4130, 6).ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0x60, 0x85, 0xED, 0x60, 0 }));
        Assert.That(unrelated.ProgramRom.Length, Is.EqualTo(32768));
    }

    private byte[] PointerMenu()
    {
        var image = Image(256, 512, 0);
        Cursor(image, 3);
        byte[] handoff = [0xA9, 60, 0x8D, 7, 0x41, 0xA9, 61, 0x8D, 8, 0x41, 0xA5, 0x18, 0x4C, 0, 0x80];
        handoff.CopyTo(image, Fixed + 0x800);
        byte[] lookup = [0x48, 0xA2, 0, 0xBD, 0x80, 0x80, 0x9D, 0xBC, 1, 0xE8, 0xE0, 53, 0x90, 0xF5, 0x68,
            0x0A, 0xAA, 0xBD, 0, 0x81, 0x8D, 0xBD, 1, 0xBD, 1, 0x81, 0x8D, 0xBE, 1];
        lookup.CopyTo(image, Lower);
        byte[] setup = [0xBD, 0, 2, 0x60, 0xA9, 0, 0xA2, 0, 0x20, 0, 0,
            0xA2, 0, 0x8E, 0x18, 0x20, 0xA2, 0, 0x8E, 0x1A, 0x20, 0xA2, 0, 0x8E, 6, 0x41,
            0xA2, 0, 0x8E, 10, 0x41, 0xA2, 0, 0x8E, 0, 0x41, 0xA2, 0, 0x8E, 11, 0x41,
            0xA2, 0, 0x8E, 7, 0x41, 0xE8, 0x8E, 8, 0x41, 0x6C, 0xFC, 0xFF];
        setup.CopyTo(image, Lower + 0x80);
        byte[] table = [6, 0x81, 18, 0x81, 30, 0x81];
        table.CopyTo(image, Lower + 0x100);
        byte[] first = [1, 0x22, 0x40, 1, 0, 0x30, 0x40, 0x81];
        byte[] second = [0, 0, 0x16, 5, 0xC6, 0x10, 0x40, 0x81];
        byte[] third = [0, 0x11, 0x24, 4, 0x24, 0x20, 0x40, 0x81];
        first.CopyTo(image, Lower + 0x106);
        second.CopyTo(image, Lower + 0x112);
        third.CopyTo(image, Lower + 0x11E);
        image[Lower + 0x140] = 0x60;
        Selection(image, 0x240, 32, 0x1300, 1);
        Selection(image, 0x16, 2, 0x1C0, 2);
        Selection(image, 0x124, 4, 0xA20, 3);
        return image;
    }

    private byte[] IndexedMenu()
    {
        var image = Image(256, 256, 0);
        Cursor(image, 4);
        byte[] copy = [0xA2, 0xFF, 0xE8, 0xBD, 0x9C, 0xE8, 0x9D, 0, 4, 0xE0, 0x50, 0xD0, 0xF5,
            0xA9, 0, 0x85, 0, 0xA9, 0xF1, 0x85, 1, 0xA4, 0x18, 0xB1, 0, 0x8D, 1, 4,
            0xA2, 0, 0x86, 0, 0xA9, 0xF0, 0x85, 1, 0x20, 0xC0, 0xEF, 0xAD, 0x80, 4, 0x8D, 3, 4,
            0xAD, 0x81, 4, 0x8D, 4, 4, 0xC9, 8, 0xB0, 5, 0xA9, 0x8D, 0x8D, 2, 4];
        copy.CopyTo(image, Fixed + 0x2830);
        byte[] setup = [0xA9, 0, 0x20, 0, 0, 0xA0, 0, 0xAD, 0x86, 4, 0x91, 0xD8];
        setup.CopyTo(image, Fixed + 0x289C);
        byte[] registers = [11, 0x41, 0x1A, 0x20, 0, 0x41, 0x18, 0x20];
        registers.CopyTo(image, Fixed + 0x2FB1);
        byte[] lookup = [0xA2, 0, 0x86, 2, 0x20, 0xDB, 0xEF, 0xA4, 0x18, 0xB1, 0, 0x0A, 0x0A, 0x0A,
            0xA8, 0xB1, 2, 0x9D, 0x80, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF5, 0x60, 0xA9, 0xD8, 0x85,
            3, 0xA4, 0x18, 0xB1, 0, 0x29, 0xE0, 0x4A, 0x4A, 0x4A, 0x4A, 0x4A, 5, 3, 0x85, 3, 0x60];
        lookup.CopyTo(image, Fixed + 0x2FC0);
        new byte[] { 0, 0, 0xC6, 0x16, 0, 0x10, 0x45, 0 }.CopyTo(image, Fixed + 0x1800);
        new byte[] { 0x20, 7, 0x24, 0x24, 0x11, 0x20, 0x44, 1 }.CopyTo(image, Fixed + 0x1808);
        new byte[] { 0, 1, 1, 1 }.CopyTo(image, Fixed + 0x3000);
        new byte[] { 0, 5, 8, 5 }.CopyTo(image, Fixed + 0x3100);
        Selection(image, 0x16, 2, 0x1C0, 2);
        Selection(image, 0x124, 4, 0xA20, 3);
        return image;
    }

    private void Selection(byte[] image, int bank, int count, int graphics, byte value)
    {
        image[16 + bank * 8192 + 1] = value;
        image[16 + graphics * 1024 + 1] = (byte)(value + 7);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(16 + (bank + count) * 8192 - 4), 0xE100);
    }

    private void Cursor(byte[] image, byte count)
    {
        byte[] code = [0xA9, 0, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0, 0xBD, 0x60, 0xC9,
            0x99, 0xD0, 0, 0xE8, 0xC8, 0xC0, 6, 0xD0, 0xF4, 0x60];
        code.CopyTo(image, Fixed + 0x3C3);
        image[Fixed + 0x962] = count;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
