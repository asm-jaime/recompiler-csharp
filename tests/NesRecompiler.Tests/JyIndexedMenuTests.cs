using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class JyIndexedMenuTests : BoardFixture
{
    private const int ProgramSize = 2097152;
    private const int Directory = 16 + 31 * 16384 + 0x3100;

    [Test]
    public void jy_indexed_menu_should_extract_both_program_widths_and_unique_graphics_variants()
    {
        // Arrange
        var image = Menu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games.Select(game => game.ProgramRom.Length),
            Is.EqualTo(new[] { 32768, 16384, 16384, 32768 }));
        Assert.That(games.Select(game => game.ProgramRom.Span[0]),
            Is.EqualTo(new[] { 8, 98, 98, 196 }));
        Assert.That(games.Select(game => game.CharacterRom.Span[1]),
            Is.EqualTo(new[] { 205, 194, 235, 218 }));
        Assert.That(games.Take(3).Select(game => game.ResetVector),
            Is.EqualTo(new[] { 0x8120, 0xC000, 0xC000 }));
        Assert.That(games[3].ResetVector, Is.InRange(0x8000, 0xFFF9));
        Assert.That(Startup(games[3]).IndexOf(new byte[] { 0xA9, 2, 0x8D, 0xC0, 1 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(Startup(games[3]).IndexOf(new byte[] { 0x4C, 0x40, 0xC1 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void jy_indexed_menu_should_restore_the_switchable_program_and_graphics_group()
    {
        // Arrange
        var image = Menu();
        byte[] row = [14, 0x61, 0, 0, 0xE0];
        row.CopyTo(image, Directory);
        byte[] change = [0xA9, 30, 0x8D, 2, 0x80, 0xA9, 31, 0x8D, 3, 0x80, 0xA9, 0x1E, 0x8D, 0, 0xD0];
        change.CopyTo(image, 16 + 47 * 16384 + 8192);

        // Act
        var games = Games(image);
        var first = games.First();

        // Assert
        Assert.That(first.MapperNumber, Is.EqualTo(90));
        Assert.That(first.ProgramRom.Length, Is.EqualTo(262144));
        Assert.That(first.CharacterRom.Length, Is.EqualTo(262144));
        Assert.That(first.ProgramRom.Span[0], Is.EqualTo(64));
        Assert.That(first.CharacterRom.Span[1], Is.EqualTo(160));
        Assert.That(Startup(first).IndexOf(new byte[] { 0xA9, 128, 0x8D, 0, 1 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(Startup(first).IndexOf(new byte[] { 0xA9, 5, 0x8D, 0x90, 1 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(Startup(first).IndexOf(new byte[] { 0x4C, 0, 0xE0 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void jy_indexed_menu_should_reject_a_partial_row_invalid_target_or_missing_register_setup()
    {
        // Arrange
        var image = Menu();
        var truncated = image.ToArray();
        truncated[Directory + 25 + 3 + 29] = 1;
        var invalid = image.ToArray();
        invalid[Directory + 9] = 0x10;
        var other = image.ToArray();
        other[Directory + 25 + 3 + 64] = 0;

        // Act
        var games = Games(image);
        var rejected = new[] { truncated, invalid, other }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void jy_indexed_menu_should_read_the_last_character_bank_only_with_a_complete_legacy_tail()
    {
        // Arrange
        var image = Menu();
        image[5] = 255;
        image[7] &= 0xF0;
        image[9] = 0;
        image[Directory + 1] = 0xFF;
        var missing = image.AsSpan(0, image.Length - 8192).ToArray();

        // Act
        var games = Games(image);
        var broken = Games(missing);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(games[0].CharacterRom.Span[1], Is.EqualTo(255));
        Assert.That(broken, Is.Empty);
    }

    [Test]
    public void jy_indexed_menu_should_restore_the_large_program_group_before_the_game_entry()
    {
        // Arrange
        var image = Menu();
        byte[] row = [0x3E, 0, 0, 0x10, 0xE0];
        row.CopyTo(image, Directory);

        // Act
        var games = Games(image);
        var game = games.First();

        // Assert
        Assert.That(game.MapperNumber, Is.EqualTo(90));
        Assert.That(game.ProgramRom.Length, Is.EqualTo(524288));
        Assert.That(game.ProgramRom.Span[0], Is.EqualTo(128));
        Assert.That(game.CharacterRom.Span[1], Is.EqualTo(128));
        Assert.That(Startup(game).IndexOf(new byte[] { 0xA9, 0x1E, 0x8D, 0, 0xD0 }), Is.GreaterThanOrEqualTo(0));
        Assert.That(Startup(game).IndexOf(new byte[] { 0x4C, 0x10, 0xE0 }), Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void jy_indexed_menu_should_retain_only_the_upper_slots_for_forced_high_bank_bits()
    {
        // Arrange
        var image = Menu();
        byte[] row = [14, 0xA0, 0, 0x10, 0xE1];
        row.CopyTo(image, Directory);
        byte[] change = [0xA9, 31, 0x8D, 3, 0x80, 0xA9, 30, 0x8D, 2, 0x80, 0xA9, 0x1E, 0x8D, 0, 0xD0];
        change.CopyTo(image, 16 + 15 * 16384 + 0x2110);
        byte[] inner = [9, 16, 0xAA, 0x8E, 0, 0x80, 0xE8, 0x8E, 1, 0x80, 9, 128, 0x8D, 0, 0x90];
        inner.CopyTo(image, 16 + 15 * 16384 + 0x80);

        // Act
        var games = Games(image);
        var first = games.First();

        // Assert
        Assert.That(first.MapperNumber, Is.EqualTo(90));
        Assert.That(first.ProgramRom.Length, Is.EqualTo(131072));
        Assert.That(first.CharacterRom.Length, Is.EqualTo(131072));
        Assert.That(first.ProgramRom.Span[0], Is.EqualTo(16));
        Assert.That(first.CharacterRom.Span[1], Is.EqualTo(240));
    }

    private ReadOnlySpan<byte> Startup(NromCartridge game)
    {
        Assert.That(game.Trainer.IsEmpty, Is.True);
        Assert.That(game.ResetVector, Is.InRange(0x8000, 0xFFF9));
        var console = DendyConsole.PowerOn(game);
        var bytes = new byte[Math.Min(128, 65536 - game.ResetVector)];
        for (var index = 0; index < bytes.Length; index++)
        {
            bytes[index] = console.Peek((ushort)(game.ResetVector + index));
        }
        return bytes;
    }

    private byte[] Menu()
    {
        var image = Image(90, 128, 256, 0);
        for (var index = 0; index < 256; index++)
        {
            image[16 + ProgramSize + index * 8192 + 1] = (byte)index;
        }
        byte[] rows =
        [
            4, 0x8D, 0, 0x20, 0x81,
            0x91, 0xC2, 1, 0, 0xC0,
            0x91, 0xEB, 1, 0, 0xC0,
            0x22, 0xDA, 0x88, 0x40, 0xC1,
            0x91, 0xC2, 1, 0, 0xC0
        ];
        rows.CopyTo(image, Directory);
        byte[] lookup =
        [
            0x4C, 0xAC, 4, 0xA9, 0, 0x85, 0x1D, 0x98, 0x0A, 0x26, 0x1D, 0x0A, 0x26, 0x1D, 0x85, 0x1C,
            0x98, 0x18, 0x65, 0x1C, 0x85, 0x1C, 0xA5, 0x1D, 0x69, 0, 0x85, 0x1D, 0xA5, 0x1C, 0x18,
            0x69, 0, 0x85, 0x1C, 0xA5, 0x1D, 0x69, 0xF1, 0x85, 0x1D, 0xA0, 0, 0xB1, 0x1C, 0x99, 0x80, 0,
            0xC8, 0xC0, 8, 0x90, 0xF6, 0x20, 0x10, 0xF7, 0xA5, 0x7D, 0x29, 0xC0, 0xD0, 0xF7,
            0xA5, 0x80, 0x0A, 0x8D, 0, 0x85, 9, 1, 0x8D, 1, 0x85, 0xB0, 2, 9, 2, 0x8D, 3, 0x85,
            0x29, 0xFE, 0x8D, 2, 0x85
        ];
        lookup.CopyTo(image, Directory + rows.Length);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
