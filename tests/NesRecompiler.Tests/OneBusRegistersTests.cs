using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class OneBusRegistersTests : BoardFixture
{
    private byte[] Graphics(DendyConsole console)
    {
        return Enumerable.Range(0, 8).Select(page => Video(console, page * 1024)).ToArray();
    }

    [Test]
    public void one_bus_should_start_split_waixing_roms_with_linear_mmc3_windows()
    {
        // Arrange
        var image = Image(256, 2, 2, 1);

        // Act
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(Graphics(console), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
    }

    [Test]
    public void one_bus_should_permute_native_waixing_graphics_registers()
    {
        // Arrange
        var console = Start(256, 2, 2, 1);

        // Act
        console.Write(0x2012, 9);
        console.Write(0x2013, 8);
        console.Write(0x2014, 6);
        console.Write(0x2015, 4);
        console.Write(0x2016, 11);
        console.Write(0x2017, 10);

        // Assert
        Assert.That(Graphics(console), Is.EqualTo(new[] { 4, 5, 6, 7, 8, 9, 10, 11 }));
    }

    [Test]
    public void one_bus_should_reverse_the_six_waixing_graphics_selectors_only()
    {
        // Arrange
        var console = Start(256, 4, 2, 1);
        byte[] values = [11, 10, 9, 8, 6, 4, 3, 2];

        // Act
        for (byte index = 0; index < values.Length; index++)
        {
            console.Write(0x8000, index);
            console.Write(0x8001, values[index]);
        }

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 3, 2, 6, 7 }));
        Assert.That(Graphics(console), Is.EqualTo(new[] { 4, 5, 6, 7, 8, 9, 10, 11 }));
    }

    [Test]
    public void one_bus_should_keep_the_normal_register_order_for_submapper_zero()
    {
        // Arrange
        var console = Start(256, 4, 2, 0);

        // Act
        console.Write(0x2012, 9);
        console.Write(0x2017, 12);
        console.Write(0x8000, 0);
        console.Write(0x8001, 4);
        console.Write(0x8000, 5);
        console.Write(0x8001, 15);

        // Assert
        Assert.That(Graphics(console), Is.EqualTo(new[] { 4, 5, 12, 13, 9, 0, 0, 15 }));
    }
}
