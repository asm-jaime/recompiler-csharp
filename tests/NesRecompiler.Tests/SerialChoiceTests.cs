using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SerialChoiceTests : BoardFixture
{
    private const int Last = 16 + 7 * 16384;

    [Test]
    public void serial_choice_should_skip_the_intro_and_the_unavailable_cursor_slots()
    {
        // Arrange
        var image = Paged();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        for (byte slot = 0; slot < games.Length; slot++)
        {
            var game = games[slot];
            Assert.That(game.MapperNumber, Is.EqualTo(1));
            Assert.That(game.ResetVector, Is.EqualTo(0xC040));
            Assert.That(game.ProgramRom.Span.Slice(7 * 16384 + 0x5B, 6).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, slot, 0x85, 0x2F, 0xEA, 0xEA }));
            Assert.That(game.ProgramRom.Span[7 * 16384 + 0x61], Is.EqualTo(0x20));
            Assert.That(game.ProgramRom.Span[(slot + 1) * 16384], Is.EqualTo((slot + 1) * 2));
            Assert.That(game.ProgramRom.Span[((slot + 1) % 4 + 1) * 16384], Is.Zero);
        }
    }

    [Test]
    public void serial_choice_should_check_the_cursor_bound_and_the_five_serial_stores()
    {
        // Arrange
        var image = Paged();
        var badCursor = image.ToArray();
        badCursor[Last + 0x159]++;
        var badStore = image.ToArray();
        badStore[Last + 0x2D3] = 0;
        var badPage = image.ToArray();
        badPage.AsSpan(16 + 16384, 16384).Fill(0xFF);

        // Act
        var games = Games(image);
        var rejected = new[] { badCursor, badStore, badPage }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(4));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    [Test]
    public void serial_choice_should_run_the_selected_interrupt_branch_before_enabling_the_screen()
    {
        // Arrange
        var image = InterruptMenu();

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        byte[] choices = [0x42, 0x52, 0x62];
        for (var index = 0; index < games.Length; index++)
        {
            var game = games[index];
            Assert.That(game.MapperNumber, Is.EqualTo(1));
            Assert.That(game.ResetVector, Is.EqualTo(0xC000));
            Assert.That(game.NmiVector, Is.EqualTo(0xE080));
            Assert.That(game.ProgramRom.Span.Slice(7 * 16384 + 0x500, 5).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, choices[index], 0x4C, 9, 0xC6 }));
            Assert.That(game.ProgramRom.Span.Slice(7 * 16384 + 0x106, 5).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, 0, 0x8D, 1, 0x20 }));
        }
    }

    [Test]
    public void serial_choice_should_require_an_interrupt_that_calls_the_menu_and_distinct_handlers()
    {
        // Arrange
        var image = InterruptMenu();
        var bad = image.ToArray();
        bad[Last + 0x2087] = 0;
        var duplicate = image.ToArray();
        duplicate[Last + 0x61C] = 0x42;

        // Act
        var games = Games(image);
        var rejected = new[] { bad, duplicate }.Select(Games).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(3));
        Assert.That(rejected.All(children => children.Length == 0), Is.True);
    }

    private byte[] Paged()
    {
        var image = Image(1, 8, 16);
        byte[] launch = [0x20, 0xE9, 0xC0, 0x20, 0x36, 0xC1, 0x20, 0x58, 0xC4, 0x20, 0x7B, 0xC2,
            0x20, 0x75, 0xC0, 0xA5, 0x2F, 0x18, 0x69, 1, 0x20, 0xC3, 0xC2, 0x4C, 0, 0x80];
        byte[] cursor = [0xA9, 0, 0x85, 0x2F, 0xA5, 0x11, 0xC9, 8, 0xF0, 0x1D, 0xC9, 4,
            0xD0, 0xF6, 0x20, 0x37, 0xC3, 0xA9, 0x1F, 0x85, 0x34, 0x20, 0x95, 0xC3, 0xA5, 0x2F,
            0xC9, 5, 0xD0, 4, 0xA9, 0xFF, 0x85, 0x2F, 0xE6, 0x2F, 0x4C, 0x44, 0xC1,
            0xA5, 0x11, 0xD0, 0xFC, 0xA5, 0x2F, 0xC9, 4, 0xB0, 0xC5, 0xA9, 0, 0x85, 0x33, 0x60];
        launch.CopyTo(image, Last + 0x5B);
        cursor.CopyTo(image, Last + 0x140);
        Writer(image, 0x2C3);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Last + 16380), 0xC040);
        return image;
    }

    private byte[] InterruptMenu()
    {
        var image = Image(1, 8, 9);
        byte[] screen = [0xA9, 0x8A, 0x8D, 0, 0x20, 0x85, 0xA5, 0xA9, 0x1E, 0x8D, 1, 0x20, 0xA2, 0, 0x8E, 5, 0x20];
        screen.CopyTo(image, Last + 0xFF);
        byte[] interrupt = [0xAD, 0, 1, 0xC9, 10, 0xD0, 7, 0x20, 0, 0xC5, 0x20, 0x40, 0xC1, 0x40];
        interrupt.CopyTo(image, Last + 0x2080);
        byte[] handler = [0xCE, 0x80, 1, 0xAD, 0x80, 1, 0xC9, 0, 0xD0, 8];
        handler.CopyTo(image, Last + 0x500);
        byte[] branches = [0xA9, 8, 0x25, 0x24, 0xF0, 0x49, 0xAD, 0, 5, 0xC9, 0x42, 0xD0, 14,
            0x20, 0x46, 0xE0, 0xA9, 0, 0x8D, 0, 1, 0xA9, 1, 0x8D, 0x5E, 1, 0x60,
            0xC9, 0x52, 0xD0, 25, 0xA9, 2, 0x8D, 0x5E, 1, 0xA9, 2, 0x20, 0x28, 0xC2,
            0x20, 0xCF, 0xDF, 0xA9, 0, 0xAA, 0x20, 0xE2, 0xAD, 0xA9, 0, 0x8D, 0, 1, 0x60,
            0xC9, 0x62, 0xD0, 19, 0xA9, 3, 0x20, 0x28, 0xC2, 0x20, 0xDB, 0xDE, 0xA9, 0, 0xAA,
            0x20, 0x50, 0xAB, 0xA9, 0, 0x8D, 0, 1, 0x60];
        branches.CopyTo(image, Last + 0x600);
        Writer(image, 0x228);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Last + 16378), 0xE080);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(Last + 16380), 0xC000);
        return image;
    }

    private void Writer(byte[] image, int offset)
    {
        byte[] writer = [0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0, 0x4A, 0x8D, 0, 0xE0,
            0x4A, 0x8D, 0, 0xE0, 0x60];
        writer.CopyTo(image, Last + offset);
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
