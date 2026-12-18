using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class VblankReadTests : BoardFixture
{
    [Test]
    public void status_read_before_vblank_should_suppress_one_flag_and_nmi_only()
    {
        // Arrange
        var console = Start(0, 1, 0);
        console.Write(0x2000, 0x80);
        while (console.Cycles < DendyConsole.FirstFrameCycles - 1)
        {
            console.Read(0);
        }

        // Act
        var before = console.Read(0x3FFA);
        console.Read(0);
        var suppressed = console.TakeNmi();
        var after = console.Read(0x2002);
        while (console.Cycles <= DendyConsole.FirstFrameCycles + DendyConsole.CyclesPerFrame)
        {
            console.Read(0);
        }

        // Assert
        Assert.That(before & 0x80, Is.Zero);
        Assert.That(suppressed, Is.False);
        Assert.That(after & 0x80, Is.Zero);
        Assert.That(console.TakeNmi(), Is.True);
        Assert.That(console.Read(0x2002) & 0x80, Is.EqualTo(0x80));
    }

    [Test]
    public void status_read_during_power_up_should_not_suppress_first_vblank()
    {
        // Arrange
        var console = Start(0, 1, 0);
        console.Write(0x2000, 0x80);
        while (console.Cycles < DendyConsole.FirstFrameCycles - 2)
        {
            console.Read(0);
        }

        // Act
        var before = console.Read(0x2002);
        console.Read(0);
        console.Read(0);

        // Assert
        Assert.That(before & 0x80, Is.Zero);
        Assert.That(console.TakeNmi(), Is.True);
        Assert.That(console.Read(0x2002) & 0x80, Is.EqualTo(0x80));
    }
}
