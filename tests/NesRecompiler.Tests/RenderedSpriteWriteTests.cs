using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RenderedSpriteWriteTests
{
    private DendyConsole Start(int line, int dot)
    {
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(new NromImage().Bytes));
        console.Write(0x2004, 0xA5);
        console.Write(0x2003, 0);
        console.Write(0x2001, 0x18);
        var target = DendyConsole.FirstFrameCycles + ((21 + line) * 341 + dot) / 3;
        while (console.Cycles < target - 1)
        {
            console.Read(0);
        }
        return console;
    }

    [Test]
    public void rendered_sprite_writes_should_leave_data_intact_and_advance_one_entry()
    {
        // Arrange
        foreach (var line in new[] { -1, 1, 12, 239 })
        {
            var console = Start(line, 42);

            // Act
            console.Write(0x2004, 0x55);
            var address = console.SpriteAddress;
            console.Write(0x2001, 0);
            console.Write(0x2003, 0);

            // Assert
            Assert.That(address, Is.EqualTo(4), $"line {line}");
            Assert.That(console.Read(0x2004), Is.EqualTo(0xA5));
        }
    }

    [Test]
    public void sprite_fetch_should_keep_resetting_the_address_until_dot_320()
    {
        // Arrange
        var console = Start(20, 315);

        // Act
        console.Write(0x2004, 0x55);
        var address = console.SpriteAddress;
        console.Read(0);

        // Assert
        Assert.That(address, Is.EqualTo(4));
        Assert.That(console.SpriteAddress, Is.Zero);
    }

    [Test]
    public void sprite_writes_after_fetch_should_advance_without_overwriting_data()
    {
        // Arrange
        var console = Start(21, 321);

        // Act
        console.Write(0x2004, 0x55);
        console.Read(0);

        // Assert
        Assert.That(console.SpriteAddress, Is.EqualTo(4));
    }

    [Test]
    public void sprite_writes_after_visible_lines_should_store_one_byte()
    {
        // Arrange
        var console = Start(240, 42);

        // Act
        console.Write(0x2004, 0x55);
        var address = console.SpriteAddress;
        console.Write(0x2003, 0);

        // Assert
        Assert.That(address, Is.EqualTo(1));
        Assert.That(console.Read(0x2004), Is.EqualTo(0x55));
    }
}
