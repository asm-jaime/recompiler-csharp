using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FkLaunchArgumentTests : BoardFixture
{
    private const int Loader = 16 + 0x2280;
    private const int Caller = 16 + 0x23C0;

    [Test]
    public void fk23c_should_copy_an_index_register_argument_before_the_final_jump()
    {
        // Arrange
        var image = Collection([0xA2, 7, 0x4C, 0x40, 0xEA]);
        byte[] setup = [0x78, 0xD8, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 1, 0x85, 1, 0xA0, 0];
        setup.CopyTo(image, Loader - setup.Length);
        var shortCopy = image.ToArray();
        shortCopy[Loader + 10] = 23;

        // Act
        var games = Games(image);
        var invalid = Games(shortCopy);

        // Assert
        Assert.That(games[0].Trainer.IsEmpty, Is.True);
        Assert.That(games[1].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[1].Trainer.Span[..16].ToArray(), Is.EqualTo(new byte[]
            { 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 1, 0x85, 1, 0xA0, 0, 0xA2, 7, 0x4C, 0x40, 0xEA }));
        Assert.That(invalid[1].ResetVector, Is.EqualTo(0xE000));
    }

    [Test]
    public void fk23c_should_preserve_the_inhibit_bit_stored_by_y_in_the_caller()
    {
        // Arrange
        var image = Collection([0x4C, 0x40, 0xEA]);
        byte[] start = [0x78, 0xD8, 0xA0, 0x40, 0x8E, 0x10, 0x40, 0x8C, 0x17, 0x40, 0x8E, 0x15, 0x40,
            0x4C, 0x80, 0xE2];
        start.CopyTo(image, Caller);
        var unrelated = image.ToArray();
        unrelated[Caller + 8] = 0x16;

        // Act
        var games = Games(image);
        var ordinary = Games(unrelated);

        // Assert
        Assert.That(games[1].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[1].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0x40, 0x8D, 0x17, 0x40, 0x4C, 0x40, 0xEA }));
        Assert.That(ordinary[1].ResetVector, Is.EqualTo(0xEA40));
    }

    [Test]
    public void fk23c_should_keep_zero_page_arguments_after_stack_setup_and_frame_irq_inhibit()
    {
        // Arrange
        var image = Collection([0x4C, 0x40, 0xEA]);
        byte[] start = [0x78, 0xA2, 0xFF, 0x9A, 0xD8, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 0x0F, 0x8D, 0x15,
            0x40, 0xA9, 0x81, 0x85, 0xA3, 0xA9, 0xC1, 0x85, 0xA4, 0xA9, 0, 0x85, 0xA7, 0x4C, 0x80, 0xE2];
        start.CopyTo(image, Caller);

        // Act
        var games = Games(image);

        // Assert
        Assert.That(games[0].Trainer.IsEmpty, Is.True);
        Assert.That(games[1].Trainer.Span[..20].ToArray(), Is.EqualTo(new byte[]
            { 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 0x81, 0x85, 0xA3, 0xA9, 0xC1, 0x85, 0xA4,
                0xA9, 0, 0x85, 0xA7, 0x4C, 0x40, 0xEA }));
    }

    [Test]
    public void fk23c_should_use_the_indexed_entry_when_the_next_copy_is_unreachable_after_an_indirect_jump()
    {
        // Arrange
        var image = Collection([0x4C, 0x40, 0xEA]);
        byte[] tail = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0];
        tail.CopyTo(image, Loader - tail.Length);
        var referenced = image.ToArray();
        byte[] jump = [0x4C, 0x80, 0xE2];
        jump.CopyTo(referenced, Caller);

        // Act
        var games = Games(image);
        var alternate = Games(referenced);

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFFAB, 0xE000 }));
        Assert.That(alternate.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xFFAB, 0xEA40 }));
    }

    private byte[] Collection(byte[] transfer)
    {
        var image = Image(176, 32, 64, 1);
        byte[] table = [0x8D, 0xF2, 0x5F, 0x6C, 0x35, 0, 0x10, 0xE3, 0x15, 0xE3,
            0x12, 0, 0, 0xAB, 0xFF, 0x12, 8, 0x10, 0, 0xE0];
        table.CopyTo(image, 16 + 0x2306);
        byte[] copy = [0xA2, 0, 0xBD, 0x91, 0xE2, 0x9D, 0, 2, 0xE8, 0xE0, 0x20, 0xD0, 0xF5,
            0x4C, 0, 2, 0x60, 0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xA9, 0x12, 0x8D, 0xF0, 0x5F,
            0xA9, 8, 0x8D, 0xF1, 0x5F, 0xA9, 0x10, 0x8D, 0xF2, 0x5F, .. transfer];
        copy.CopyTo(image, Loader);
        return image;
    }

    private NromCartridge[] Games(byte[] image) =>
        new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();
}
