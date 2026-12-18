using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OuterFrameSetupTests : BoardFixture
{
    [Test]
    public void locked_mmc3_should_inhibit_audio_irqs_while_a_slot_waits_with_mapper_irqs_enabled()
    {
        // Arrange
        var image = Pair([0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x58, 0xAD, 2, 0x20, 0x10, 0xFB]);

        // Act
        var games = new CartridgeSplitter().Split(image).Select(child => NromCartridge.FromINes(child)).ToArray();

        // Assert
        Assert.That(games, Has.Length.EqualTo(2));
        Assert.That(games[0].ResetVector, Is.EqualTo(0x7000));
        Assert.That(games[0].Trainer.Span[..8].ToArray(),
            Is.EqualTo(new byte[] { 0xA9, 0xC0, 0x8D, 0x17, 0x40, 0x4C, 0, 0xE1 }));
        Assert.That(games[0].Read(0xE100), Is.EqualTo(0x78));
        Assert.That(games[1].ResetVector, Is.EqualTo(0xE200));
        Assert.That(games[1].Trainer.IsEmpty, Is.True);
    }

    [Test]
    public void locked_mmc3_should_leave_early_cli_operands_and_unreachable_frame_settings_alone()
    {
        // Arrange
        var operand = Pair([0xA9, 0x58, 0x20, 0, 0xE4]);
        var unreachable = Pair([0x58, 0x20, 0, 0xE4, 0x4C, 0, 0xE2]);

        // Act
        var games = new[] { operand, unreachable }.Select(image =>
            NromCartridge.FromINes(new CartridgeSplitter().Split(image)[0])).ToArray();

        // Assert
        Assert.That(games.Select(game => game.ResetVector), Is.EqualTo(new[] { 0xE100, 0xE100 }));
        Assert.That(games.All(game => game.Trainer.IsEmpty), Is.True);
    }

    [Test]
    public void locked_mmc3_should_respect_an_irq_handler_that_reads_apu_status()
    {
        // Arrange
        var image = Pair([0x58, 0x20, 0, 0xE4]);
        byte[] acknowledge = [0xAD, 0x15, 0x40, 0x8D, 0, 0xE0, 0x40];
        acknowledge.CopyTo(image, 16 + 15 * 8192 + 0x300);

        // Act
        var game = NromCartridge.FromINes(new CartridgeSplitter().Split(image)[0]);

        // Assert
        Assert.That(game.ResetVector, Is.EqualTo(0xE100));
        Assert.That(game.Trainer.IsEmpty, Is.True);
    }

    private byte[] Pair(byte[] prefix)
    {
        var image = Image(45, 16, 32);
        var bank = 16 + 15 * 8192;
        byte[] reset = [.. prefix, 0xA9, 0xC0, 0x8D, 0x17, 0x40, 0x4C, 0, 0xE5];
        reset.CopyTo(image, bank + 0x100);
        byte[] irq = [0x48, 0x8D, 0, 0xE0, 0x68, 0x40];
        irq.CopyTo(image, bank + 0x300);
        image[bank + 8191] = 0xE3;
        for (var index = 0; index < 2; index++)
        {
            byte[] launch = [0xA9, (byte)(index * 128), 0x8D, 0, 0x60, 0xA9, (byte)(index * 16),
                0x8D, 0, 0x60, 0xA9, 14, 0x8D, 0, 0x60, 0xA9, 0xF0, 0x8D, 0, 0x60, 0x4C, 0, (byte)(0xE1 + index)];
            launch.CopyTo(image, 64 + index * 32);
        }
        return image;
    }
}
