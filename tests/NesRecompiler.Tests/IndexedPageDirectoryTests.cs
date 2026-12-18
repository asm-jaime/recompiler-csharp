using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IndexedPageDirectoryTests : BoardFixture
{
    private byte[] CursorDirectory()
    {
        var image = Image(314, 8, 8);
        var menu = 16 + 7 * 16384;
        new byte[] { 0xA2, 0, 0x86, 9, 0xA2, 0xC2, 0x86, 10 }.CopyTo(image, menu + 0x40);
        new byte[] { 3, 0, 1, 2, 0, 1, 2, 3 }.CopyTo(image, menu + 0x200);
        new byte[] { 0xA5, 3, 0x38, 0xE5, 4, 0xA8, 0xB1, 9, 0x85, 1, 0xAA }.CopyTo(image, menu + 0x90);
        byte[] reads = [0x86, 1, 0xA5, 1, 0x20, 0, 0xC4, 0xA4, 1,
            0xB9, 0, 0xC3, 0x85, 0x54, 0xB9, 4, 0xC3, 0x85, 0x55, 0xB9, 8, 0xC3, 0x85, 0x56,
            0xB9, 12, 0xC3, 0x85, 0x51, 0xB9, 16, 0xC3, 0x85, 0x50];
        reads.CopyTo(image, menu + 0x120);
        new byte[] { 0x80, 0xA2, 0x86, 0, 0, 0x40, 0x81, 0, 0, 1, 1, 0, 0x81, 0xC2, 0xA3, 0, 1, 2, 3, 0 }
            .CopyTo(image, menu + 0x300);
        new byte[] { 0xA5, 0x54, 0x8D, 0, 0x50, 0xA5, 0x55, 0x8D, 1, 0x50, 0xA5, 0x56, 0x8D, 2, 0x50, 0x6C, 0x50, 0 }
            .CopyTo(image, menu + 0x380);
        new byte[] { 0xC9, 3, 0xF0, 1, 0x60, 0xA9, 22, 0x8D, 0xFF, 7, 0xA9, 1, 0x85, 1, 0x60 }
            .CopyTo(image, menu + 0x400);
        return image;
    }

    [Test]
    public void mapper314_should_keep_the_game_reset_bytes_visible_after_starting_the_shared_graphics_service()
    {
        // Arrange
        var image = CursorDirectory();
        var menu = 16 + 7 * 16384;
        new byte[] { 0x20, 0, 0xC5 }.CopyTo(image, menu + 0x120 + 34);
        new byte[] { 0xA5, 1, 0xC9, 2, 0xF0, 5, 0xC9, 9, 0xF0, 1, 0x60,
            0x20, 0x20, 0xC5, 0xA5, 0x54, 0x8D, 0xD8, 1, 0x60 }.CopyTo(image, menu + 0x500);
        new byte[] { 0xA2, 0x80, 0xA0, 0, 0xA9, 0xEA, 0x99, 0x80, 1, 0xC8, 0xCA, 0xD0, 0xF7,
            0xA2, 16, 0xA0, 0, 0xB9, 0x60, 0xC5, 0x99, 0xD0, 1, 0xC8, 0xCA, 0xD0, 0xF6, 0x60 }
            .CopyTo(image, menu + 0x520);
        new byte[] { 0x55, 0x55 }.CopyTo(image, 16 + 4 * 16384 - 4);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[3]);

        // Assert
        Assert.That(game.ResetVector, Is.EqualTo(0x7000));
        Assert.That(game.MapperNumber, Is.EqualTo(314));
        Assert.That(game.CharacterRom.Length, Is.EqualTo(32768));
        Assert.That(game.ProgramRom.Span.Slice(32764, 2).ToArray(), Is.EqualTo(new byte[] { 0x55, 0x55 }));
        Assert.That(game.Trainer.Span.IndexOf(new byte[] { 0xA9, 0x80, 0x8D, 1, 0x50 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper314_should_follow_the_cursor_permutation_and_retain_modifiers_for_shared_pages()
    {
        // Arrange
        var image = CursorDirectory();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 2, 0, 2, 4 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[0]), Is.EqualTo(new[] { 40, 0, 40, 56 }));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x8101, 0xC202, 0xA303 }));
        Assert.That(games[0].Trainer.Span[..8].ToArray(), Is.EqualTo(new byte[] { 0xA9, 22, 0x8D, 0xFF, 7, 0x4C, 2, 0xC2 }));
        Assert.That(games[3].ProgramRom.Length, Is.EqualTo(32768));
    }

    private byte[] TextDirectory()
    {
        var image = Image(289, 16, 0);
        var menu = 16;
        new byte[] { 0xA2, 2, 0xA0, 0, 0x86, 0x4C, 0x60 }.CopyTo(image, menu + 0x100);
        byte[] copy = [0x0A, 0xA8, 0xB9, 0, 0xC2, 0x85, 0x4E, 0xC8, 0xB9, 0, 0xC2, 0x85, 0x4F, 0xA5, 0x4C,
            0x0A, 0xAA, 0xA0, 0, 0xB1, 0x4E, 0x99, 0, 3, 0xC8, 0xCA, 0xD0, 0xF7];
        copy.CopyTo(image, menu + 0x140);
        new byte[] { 0x10, 0xC2, 0x12, 0xC2 }.CopyTo(image, menu + 0x200);
        new byte[] { 0x30, 0xC3, 0x40, 0xC3 }.CopyTo(image, menu + 0x210);
        new byte[] { 0x41, 0x42, 0x24, 4, 0x81, 0, 0xA0, 0, 0xC5 }.CopyTo(image, menu + 0x330);
        new byte[] { 0x43, 0x24, 8, 0x82, 0, 0x80, 0x30, 0xC5 }.CopyTo(image, menu + 0x340);
        new byte[] { 0xB1, 0, 0xC9, 0x24, 0xF0, 6, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF4, 0xC8 }.CopyTo(image, menu + 0x400);
        new byte[] { 0xA9, 1, 0x8D, 0, 0x60, 0xA5, 8, 0x8D, 1, 0x60, 0xA9, 0, 0x8D, 6, 0x20 }
            .CopyTo(image, menu + 0x420);
        new byte[] { 0x20, 0x70, 0xC5, 0xA9, 12, 0x8D, 0, 0x60, 0xA9, 7, 0x8D, 1, 0x60, 0xA2, 8, 0x4C, 4, 0xC0 }
            .CopyTo(image, menu + 0x500);
        new byte[] { 0xA9, 2, 0x8D, 0, 0x60, 0xA9, 8, 0x8D, 1, 0x60, 0x4C, 1, 0xC3 }.CopyTo(image, menu + 0x530);
        new byte[] { 0xA0, 0, 0xB9, 0x90, 0xC5, 0x99, 0x40, 1, 0xC8, 0xC0, 3, 0x90, 0xF5, 0x60 }
            .CopyTo(image, menu + 0x570);
        new byte[] { 0x1B, 0x50, 0x60 }.CopyTo(image, menu + 0x590);
        return image;
    }

    [Test]
    public void mapper289_should_keep_the_graphics_bank_and_rebase_the_switches_in_the_copied_service()
    {
        // Arrange
        var image = TextDirectory();
        byte[] game = [0x20, 0x70, 0xC5, 0xA9, 5, 0x8D, 0, 0x60, 0xA9, 6, 0x8D, 1, 0x60, 0x4C, 0, 0x80];
        game.CopyTo(image, 16 + 0x500);
        image[16 + 0x57A] = 24;
        byte[] service = [0xA9, 1, 0x8D, 0, 0x60, 0xA9, 4, 0x8D, 1, 0x60, 0x20, 0x50, 0xF3,
            0xA9, 5, 0x8D, 0, 0x60, 0xA9, 6, 0x8D, 1, 0x60, 0x60];
        service.CopyTo(image, 16 + 0x590);

        // Act
        var extracted = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[0]);

        // Assert
        Assert.That(extracted.MapperNumber, Is.EqualTo(289));
        Assert.That(extracted.CharacterRom.IsEmpty);
        Assert.That(extracted.ResetVector, Is.EqualTo(0x7000));
        Assert.That(extracted.ProgramRom.Length, Is.EqualTo(65536));
        Assert.That(extracted.ProgramRom.Span[0], Is.EqualTo(12));
        Assert.That(extracted.ProgramRom.Span[32768], Is.EqualTo(8));
        Assert.That(extracted.Trainer.Span.IndexOf(new byte[] { 0xA9, 2, 0x8D, 1, 0x60, 0x20, 0x50, 0xF3 }), Is.GreaterThan(0));
        Assert.That(extracted.Trainer.Span.IndexOf(new byte[] { 0xA9, 0, 0x8D, 1, 0x60, 0x60 }), Is.GreaterThan(0));
    }

    [Test]
    public void mapper289_should_resolve_a_reset_vector_in_the_selected_page_before_reading_the_next_handler()
    {
        // Arrange
        var image = TextDirectory();
        new byte[] { 0xA9, 4, 0x8D, 0, 0x60, 0xA9, 3, 0x8D, 1, 0x60, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 0x500);
        new byte[] { 0x39, 0x81 }.CopyTo(image, 16 + 4 * 16384 - 4);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games[0].ResetVector, Is.EqualTo(0x8139));
        Assert.That(games[0].ProgramRom.Span[0], Is.EqualTo(6));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC301));
    }

    [Test]
    public void mapper289_should_resolve_text_records_with_graphics_and_program_switches_in_different_banks()
    {
        // Arrange
        var image = TextDirectory();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(game => NromCartridge.FromINes(game)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ProgramRom.Span[0]), Is.EqualTo(new[] { 14, 16 }));
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 0, 2 }));
        Assert.That(games.Select(game => game.VerticalMirroring), Is.EqualTo(new[] { false, true }));
        Assert.That(games[0].CharacterRom.Span[0], Is.EqualTo(9));
        Assert.That(games[1].CharacterRom.IsEmpty);
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0xA2, 8, 0x4C, 4, 0xC0 }), Is.GreaterThan(0));
        Assert.That(games[0].Trainer.Span.IndexOf(new byte[] { 0x1B, 0x50, 0x60 }), Is.GreaterThan(0));
        Assert.That(games[1].ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xC301));
    }
}
