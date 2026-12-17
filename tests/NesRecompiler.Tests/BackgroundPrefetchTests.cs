using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BackgroundPrefetchTests
{
    private DendyConsole BlankAt(int dot, int lead, byte low, byte mask, NromImage? image = null)
    {
        image ??= new NromImage();
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        var line = 20;
        while ((341 * line + dot) % 3 != 0)
        {
            line++;
        }
        var disable = DendyConsole.FirstFrameCycles + (341 * (line + 21) + dot) / 3;
        while (console.Cycles < disable - 45)
        {
            console.Read(0);
        }
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, low);
        console.Write(0x2007, 1);
        console.Write(0x2007, 2);
        console.Write(0x2007, 3);
        console.Write(0x2000, 4);
        console.Write(0x2001, mask);
        while (console.Cycles < disable - lead - 2)
        {
            console.Read(0);
        }
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, low);
        while (console.Cycles < disable - 1)
        {
            console.Read(0);
        }
        console.Write(0x2001, 0);
        console.Read(0);
        console.Read(0);
        console.Read(0);
        return console;
    }

    private int Palette(DendyConsole console, byte low)
    {
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, low);
        return console.Read(0x2007) & 63;
    }

    [Test]
    public void horizontal_scroll_at_dot_258_should_select_the_first_tile_on_the_next_line()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes.AsSpan(image.ProgramStart + 16384 + 16, 8).Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        console.Write(0x2007, 0x0F);
        console.Write(0x2007, 0x2A);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 2);
        console.Write(0x2007, 1);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2001, 0x0A);
        var cycle = DendyConsole.FirstFrameCycles + (341 * 21 + 258) / 3;
        while (console.Cycles < cycle - 1)
        {
            console.Read(0);
        }

        // Act
        console.Write(0x2005, 16);
        console.Write(0x2005, 0);
        while (console.Cycles < cycle + 40)
        {
            console.Read(0);
        }

        // Assert
        Assert.That(console.Pixels[256..264], Is.All.EqualTo(0x2A));
        Assert.That(console.Pixels[264..272], Is.All.EqualTo(0x0F));
    }

    [Test]
    public void blanking_at_line_end_should_preserve_the_vertical_step_then_reload_the_column()
    {
        // Arrange
        var image = new NromImage();
        var patterns = image.Bytes.AsSpan(image.ProgramStart + 16384);
        patterns[0x0F12] = 17;
        patterns[0x0F0F] = 23;
        var observed = new List<byte>();

        // Act
        foreach (var dot in new[] { 256, 257, 258, 259 })
        {
            var console = BlankAt(dot, 6, 15, 8, image);
            console.Read(0x2007);
            observed.Add(console.Read(0x2007));
        }

        // Assert
        Assert.That(observed, Is.EqualTo(new byte[] { 17, 23, 23, 23 }));
    }

    [Test]
    public void forced_blanking_should_keep_completed_background_prefetch_advances()
    {
        // Arrange
        foreach (var (dot, steps) in new[] { (327, 0), (328, 1), (329, 1), (335, 1), (336, 2), (340, 2), (341, 2) })
        {
            foreach (byte mask in new byte[] { 8, 16, 24 })
            {
                var console = BlankAt(dot, 6, 15, mask);
                var expected = new[] { 1, 2, 3 };
                expected[steps] = 17;

                // Act
                console.Write(0x2007, 17);

                // Assert
                Assert.That(new[] { Palette(console, 15), Palette(console, 16), Palette(console, 17) },
                    Is.EqualTo(expected), $"Mask {mask}, dot {dot}");
            }
        }
    }

    [Test]
    public void prefetch_should_ignore_fetches_overwritten_by_a_late_address_load()
    {
        // Arrange
        foreach (var (dot, advances) in new[] { (338, 2), (339, 1), (340, 1), (347, 0), (348, 0), (349, 1) })
        {
            var console = BlankAt(dot, 4, 15, 8);

            // Act
            console.Write(0x2007, 17);

            // Assert
            Assert.That(Palette(console, (byte)(15 + advances)), Is.EqualTo(17), $"Dot {dot}");
        }
    }

    [Test]
    public void prefetch_should_wrap_coarse_x_into_the_other_nametable()
    {
        // Arrange
        foreach ((byte low, int dot, byte column) in new (byte, int, byte)[] { (31, 328, 0), (30, 336, 0), (31, 336, 1) })
        {
            var console = BlankAt(dot, 6, low, 16);

            // Act
            console.Write(0x2007, 17);
            console.Write(0x2006, 0x3B);
            console.Write(0x2006, column);
            console.Read(0x2007);

            // Assert
            Assert.That(console.Read(0x2007), Is.EqualTo(17));
            Assert.That(Palette(console, low), Is.EqualTo(1));
        }
    }

    [Test]
    public void prefetch_should_leave_the_address_alone_when_both_layers_are_off()
    {
        // Arrange
        var console = BlankAt(340, 6, 15, 0);

        // Act
        console.Write(0x2007, 17);

        // Assert
        Assert.That(Palette(console, 15), Is.EqualTo(17));
        Assert.That(Palette(console, 16), Is.EqualTo(2));
    }

    [Test]
    public void forced_blanking_should_keep_in_flight_pixels_on_the_original_tile()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes.AsSpan(image.ProgramStart + 16384 + 16, 8).Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        console.Write(0x2007, 0x0F);
        console.Write(0x2007, 0x2A);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 10);
        console.Write(0x2007, 1);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2001, 0x0A);
        while (console.Cycles < 29806)
        {
            console.Read(0);
        }

        // Act
        console.Write(0x2001, 2);
        console.Read(0);
        console.Read(0);

        // Assert
        Assert.That(console.Pixels[80..85], Is.All.EqualTo(0x2A));
        Assert.That(console.Pixels[85..88], Is.All.EqualTo(0x0F));
    }
}
