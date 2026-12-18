using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SharedWindowTests : BoardFixture
{
    [Test]
    public void shared_window_should_enter_both_games_without_enabling_the_menu_display()
    {
        // Arrange
        var image = SharedImage();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Select(game => game.MapperNumber), Is.EqualTo(new[] { 241, 241 }));
        Assert.That(games.All(game => game.ProgramRom.Length == 131072), Is.True);
        for (var bank = 0; bank < 4; bank++)
        {
            var patch = bank * 32768 + 0x4100;
            Assert.That(games[0].ProgramRom.Span.Slice(patch, 7).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, 0, 0x85, 2, 0x4C, 0, 0xCA }));
            Assert.That(games[1].ProgramRom.Span.Slice(patch, 7).ToArray(),
                Is.EqualTo(new byte[] { 0xA9, 1, 0x85, 2, 0x4C, 0x40, 0xC5 }));
        }
    }

    [Test]
    public void shared_window_should_use_the_banked_application_dispatch_before_drawing_the_cursor()
    {
        // Arrange
        var image = Application();

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games.Length, Is.EqualTo(2));
        var patch = 2 * 32768;
        Assert.That(games[0].ProgramRom.Span.Slice(patch, 3).ToArray(),
            Is.EqualTo(new byte[] { 0x4C, 0x10, 0x83 }));
        Assert.That(games[1].ProgramRom.Span.Slice(patch, 3).ToArray(),
            Is.EqualTo(new byte[] { 0x4C, 0x60, 0x80 }));
        Assert.That(games[0].ProgramRom.Span[..3].ToArray(), Is.EqualTo(image.AsSpan(16, 3).ToArray()));
    }

    [Test]
    public void shared_window_should_require_a_common_upper_window_and_valid_navigation()
    {
        // Arrange
        var image = SharedImage();
        image[16 + 32768 + 0x4620] = 2;
        var missing = Application();
        missing[16 + 2 * 32768 + 0x47] = 0;

        // Act
        var unrelated = new CartridgeSplitter().Split(image);
        var incomplete = new CartridgeSplitter().Split(missing);

        // Assert
        Assert.That(unrelated, Is.Empty);
        Assert.That(incomplete, Is.Empty);
    }

    private byte[] SharedImage()
    {
        var image = Image(241, 8, 0);
        var origin = 16 + 16384;
        new byte[] { 0x78, 0xD8, 0xA9, 0, 0x8D, 0, 0x80, 0x8D, 0, 0x20, 0x8D, 1, 0x20 }
            .CopyTo(image, origin);
        new byte[] { 0xA9, 0x98, 0x8D, 0, 0x20, 0xA9, 0x1E, 0x8D, 1, 0x20 }.CopyTo(image, origin + 0x100);
        new byte[] { 0xE0, 8, 0xD0, 18, 0xA2, 16, 0x20, 0, 0xA0, 0xCA, 0xD0, 0xFA,
            0xA5, 2, 0xD0, 3, 0x4C, 0, 0xCA, 0x4C, 0x40, 0xC5, 0xE0, 16, 0xD0, 30, 0xA5, 2 }
            .CopyTo(image, origin + 0x170);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(origin + 16384 - 4), 0xC000);
        RepeatUpperBank(image);
        return image;
    }

    private byte[] Application()
    {
        var image = Image(241, 8, 0);
        var origin = 16 + 16384;
        new byte[] { 0x4C, 0x4E, 0xC0, 0x4C, 0xF0, 3, 0x4C, 0, 0xC2 }.CopyTo(image, origin);
        new byte[] { 0xA9, 2, 0x85, 0xF1, 0x20, 0xB0, 0xC1, 0x20, 0, 0xC3 }.CopyTo(image, origin + 0x190);
        new byte[] { 0x8D, 1, 0x80, 0x60 }.CopyTo(image, origin + 0x1B0);
        new byte[] { 0x20, 0x90, 0xC1, 0x20, 0, 0xC4, 0x4C, 0, 0x80 }.CopyTo(image, origin + 0x150);
        byte[] cursor = [0xA5, 0x80, 0xC9, 5, 0xD0, 3, 0x4C, 0x20, 0x80, 0xC9, 0x18, 0xD0, 3, 0x4C, 0x20,
            0x80, 0xC9, 13, 0xD0, 3, 0x4C, 0x57, 0x80];
        cursor.CopyTo(image, 16 + 2 * 32768 + 0x40);
        new byte[] { 0xA5, 0x68, 0xC9, 0x22, 0xD0, 3, 0x4C, 0x10, 0x83, 0x20, 0, 0xC5, 0x4C, 0, 0x89 }
            .CopyTo(image, 16 + 2 * 32768 + 0x57);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(origin + 16384 - 4), 0xC000);
        RepeatUpperBank(image);
        return image;
    }

    private void RepeatUpperBank(byte[] image)
    {
        for (var bank = 1; bank < 4; bank++)
        {
            image.AsSpan(16 + 16384, 16384).CopyTo(image.AsSpan(16 + bank * 32768 + 16384));
        }
    }
}
