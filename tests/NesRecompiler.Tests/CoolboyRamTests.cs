using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CoolboyRamTests : BoardFixture
{
    [Test]
    public void coolboy_should_configure_and_lock_outer_banks_before_enabling_ram()
    {
        // Arrange
        var image = Image(268, 64, 0);
        image[10] = 7;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        console.Write(0xA001, 0);
        console.Write(0x6001, 0x40);
        console.Write(0x6003, 0x80);
        console.Write(0xA001, 0x80);
        var initialValue = console.Read(0x6001);
        console.Write(0x6001, 0x23);

        // Assert
        Assert.That(initialValue, Is.Zero);
        Assert.That(console.Read(0x6001), Is.EqualTo(0x23));
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 126, 127 }));
    }

    [Test]
    public void mindkids_should_accept_outer_bank_writes_with_ram_disabled()
    {
        // Arrange
        var console = Start(268, 64, 0, 1);

        // Act
        console.Write(0xA001, 0);
        console.Write(0x5001, 0x40);
        console.Write(0x5003, 0xA0);
        console.Write(0xA001, 0x80);
        console.Write(0x5001, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 126, 127 }));
    }

    [Test]
    public void coolboy_should_keep_other_registers_and_upper_ram_separate_from_bank_masks()
    {
        // Arrange
        var console = Start(268, 64, 0);

        // Act
        console.Write(0x7001, 0x40);
        var upperRamBanks = Banks(console);
        console.Write(0x6005, 0x40);

        // Assert
        Assert.That(upperRamBanks, Is.EqualTo(new[] { 0, 1, 62, 63 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 62, 63 }));
    }
}
