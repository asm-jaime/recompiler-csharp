using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SharedStudyMenuTests : BoardFixture
{
    [Test]
    public void study_should_set_the_cursor_before_loading_the_selected_graphics_and_discard_unused_banks()
    {
        // Arrange
        var image = GraphicsMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games.All(game => game.MapperNumber == 241 && game.ResetVector == 0x7000), Is.True);
        Assert.That(games[0].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 0, 0x8D, 15, 1, 0x4C, 0, 0x83]),
            Is.GreaterThanOrEqualTo(0));
        Assert.That(games[1].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 1, 0x8D, 15, 1, 0x4C, 0, 0x83]),
            Is.GreaterThanOrEqualTo(0));
        Assert.That(Banks(games[0]), Is.EquivalentTo(new[] { 0, 4 }));
        Assert.That(Banks(games[1]), Is.EquivalentTo(new[] { 0, 8, 12 }));
        Assert.That(Banks(games[2]), Is.EquivalentTo(new[] { 0, 16, 20 }));
    }

    [Test]
    public void study_should_keep_letter_arguments_even_when_they_share_a_bank_handler()
    {
        // Arrange
        var image = Letters();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games.Length, Is.EqualTo(3));
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0x7000, 0x7000, 0x7000 }));
        Assert.That(games[0].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 0x42, 0x4C, 8, 0x81]),
            Is.GreaterThanOrEqualTo(0));
        Assert.That(games[2].Trainer.Span.IndexOf((ReadOnlySpan<byte>)[0xA9, 0x44, 0x4C, 8, 0x81]),
            Is.GreaterThanOrEqualTo(0));
        Assert.That(Banks(games[0]), Is.EquivalentTo(new[] { 0, 4 }));
        Assert.That(Banks(games[1]), Is.EquivalentTo(new[] { 0, 8 }));
        Assert.That(Banks(games[2]), Is.EquivalentTo(new[] { 0, 4 }));
    }

    [Test]
    public void study_should_reject_unrelated_data_and_out_of_range_launch_records()
    {
        // Arrange
        var image = GraphicsMenu();
        image[16 + 0x400] = 9;
        var invalid = Letters();
        invalid[16 + 0x181] = 0;

        // Act
        var corrupt = Games(image);
        var missing = Games(invalid);

        // Assert
        Assert.That(corrupt, Is.Empty);
        Assert.That(missing, Is.Empty);
    }

    private byte[] GraphicsMenu()
    {
        var image = Image(241, 16, 0);
        byte[] code = [0xA9, 0xFF, 0x8D, 12, 1, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x20, 0, 0x85,
            0xAC, 15, 1, 0xB9, 0xF8, 0x83, 0x20, 0, 0x86, 0xAC, 15, 1, 0xB9, 0xF5, 0x83, 0xA2, 0,
            0x20, 0, 0x88, 0xAC, 15, 1, 0xB9, 0xF5, 0x83, 0x18, 0x69, 1, 0xA2, 0x10, 0x20, 0, 0x88,
            0xA9, 0xFF, 0x8D, 12, 1, 0xAE, 15, 1, 0xBD, 0, 0x84, 0x8D, 16, 1, 0xBD, 3, 0x84,
            0x8D, 17, 1, 0xBD, 6, 0x84, 0x8D, 18, 1, 0xBD, 9, 0x84, 0x8D, 19, 1, 0x20, 0, 0x89, 0x4C, 0, 2];
        code.CopyTo(image, 16 + 0x300);
        new byte[] { 1, 2, 4, 1, 2, 4, 1, 2, 4, 1, 2, 4 }.CopyTo(image, 16 + 0x400);
        new byte[] { 0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20, 0xA2, 0, 0xBD, 0, 0x87, 0x9D, 0, 6,
            0xE8, 0xD0, 0xF7, 0x20, 0, 6, 0x60 }.CopyTo(image, 16 + 0x600);
        new byte[] { 0xAC, 15, 1, 0xC0, 1, 0xF0, 10, 0xA9, 0, 0x85, 0x80, 0xA9, 0x80, 0x85, 0x81,
            0xD0, 15, 0xA9, 3, 0x8D, 0, 0x80, 0xA9, 0, 0x85, 0x80, 0xA9, 0xA0, 0x85, 0x81, 0xD0, 0 }
            .CopyTo(image, 16 + 0x700);
        new byte[] { 0xA2, 0, 0xBD, 16, 0x89, 0xC9, 0xEA, 0xF0, 6, 0x9D, 0, 2, 0xE8, 0xD0, 0xF3, 0x60,
            0xAD, 16, 1, 0x8D, 0, 0x80, 0xAD, 15, 1, 0x6C, 0x80, 0xFF }.CopyTo(image, 16 + 0x900);
        new byte[] { 0xA9, 5, 0x8D, 0, 0x80 }.CopyTo(image, 16 + 4 * 32768 + 12);
        return image;
    }

    private byte[] Letters()
    {
        var image = Image(241, 16, 0);
        byte[] select = [0xC9, 0x42, 0x90, 0xF2, 0xC9, 0x45, 0xB0, 0xEE, 0x8D, 0xFE, 0x7F,
            0x38, 0xE9, 0x42, 0x85, 0, 0x20, 0x40, 0x81, 0xA5, 0, 0x0A, 0xAA,
            0xBD, 0x80, 0x81, 0x8D, 0, 6, 0xBD, 0x81, 0x81, 0x8D, 1, 6, 0x6C, 0, 6];
        select.CopyTo(image, 16 + 0x100);
        new byte[] { 0xA2, 0, 0xBD, 0x4E, 0x81, 0x9D, 0, 5, 0xE8, 0xE0, 16, 0xD0, 0xF5, 0x60,
            0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20, 0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF }.CopyTo(image, 16 + 0x140);
        new byte[] { 0x86, 0x81, 0x8B, 0x81, 0x86, 0x81, 0xA9, 1, 0x4C, 0, 5, 0xA9, 2, 0x4C, 0, 5 }
            .CopyTo(image, 16 + 0x180);
        return image;
    }

    private int[] Banks(NromCartridge game)
    {
        var result = new List<int> { 0 };
        for (var offset = 32768; offset < game.ProgramRom.Length; offset += 32768)
        {
            if (game.ProgramRom.Span[offset] != 0)
            {
                result.Add(game.ProgramRom.Span[offset]);
            }
        }
        return result.ToArray();
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
