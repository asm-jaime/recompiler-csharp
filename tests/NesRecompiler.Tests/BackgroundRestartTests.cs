using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BackgroundRestartTests
{
    private byte[] Restart(int dot, byte fine, bool distinguishReads = false,
        bool reload = false, bool interrupt = false)
    {
        var image = new NromImage();
        var patterns = image.Bytes.AsSpan(image.ProgramStart + 16384);
        patterns[..8].Fill(0xAA);
        patterns.Slice(16, 8).Fill(0xFF);
        patterns.Slice(40, 8).Fill(0xFF);
        patterns.Slice(48, 16).Fill(0xFF);
        if (distinguishReads)
        {
            patterns.Slice(255 * 16, 8).Fill(0xAA);
            patterns.Slice(255 * 16 + 8, 8).Fill(0x33);
        }
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        byte[] palette = [13, 17, 33, 49];
        if (distinguishReads)
        {
            palette = Enumerable.Range(16, 16).Select(index => (byte)index).ToArray();
        }
        foreach (var color in palette)
        {
            console.Write(0x2007, color);
        }
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2007, 1);
        console.Write(0x2007, 2);
        console.Write(0x2007, 3);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 9);
        console.Write(0x2007, 3);
        console.Write(0x2007, 1);
        console.Write(0x2005, fine);
        console.Write(0x2005, 0);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        var line = 20;
        while ((341 * line + dot) % 3 != 0)
        {
            line++;
        }
        var target = DendyConsole.FirstFrameCycles + (341 * (line + 21) + dot) / 3;
        if (reload)
        {
            console.Write(0x2006, 0x20);
        }
        if (interrupt)
        {
            while (console.Cycles < target - 25)
            {
                console.Read(0);
            }
            console.Write(0x2001, 0x0A);
        }
        while (console.Cycles < target - 1)
        {
            console.Read(0);
        }
        if (interrupt)
        {
            console.Write(0x2001, 0);
            while (console.Cycles < target + 5)
            {
                console.Read(0);
            }
        }
        console.Write(0x2001, 0x0A);
        if (reload)
        {
            while (console.Cycles < target + 5)
            {
                console.Read(0);
            }
            console.Write(0x2006, 9);
        }
        while (console.Cycles < target + 140)
        {
            console.Read(0);
        }
        return console.Pixels.AsSpan((line + 1) * 256, 288).ToArray();
    }

    [Test]
    public void background_restart_should_skip_the_first_name_fetch_and_keep_the_next_two_tiles()
    {
        // Arrange
        foreach (byte fine in new byte[] { 0, 3, 7 })
        {
            // Act
            var early = Restart(319, fine);
            var restarted = Restart(321, fine);

            // Assert
            Assert.That(early[..(8 - fine)], Is.All.EqualTo(17));
            Assert.That(restarted[..(8 - fine)], Is.All.EqualTo(13));
            Assert.That(restarted[(8 - fine)..(16 - fine)], Is.All.EqualTo(33));
            Assert.That(restarted[(16 - fine)..(24 - fine)], Is.All.EqualTo(49));
        }
    }

    [Test]
    public void background_restart_should_preserve_the_column_after_a_missed_second_name_fetch()
    {
        // Arrange
        foreach (byte fine in new byte[] { 0, 3, 7 })
        {
            // Act
            var restarted = Restart(329, fine);

            // Assert
            Assert.That(restarted[(8 - fine)..(16 - fine)], Is.All.EqualTo(13));
            Assert.That(restarted[(16 - fine)..(24 - fine)], Is.All.EqualTo(33));
        }
    }

    [Test]
    public void background_restart_should_use_ff_for_each_missed_read_of_either_tile()
    {
        // Arrange
        var expected = new Dictionary<int, byte[]>
        {
            [320] = [17, 16, 19, 18, 17, 16, 19, 18],
            [322] = [29, 16, 31, 30, 29, 16, 31, 30],
            [324] = [29, 29, 31, 31, 29, 29, 31, 31],
            [326] = [31, 31, 31, 31, 31, 31, 31, 31]
        };
        foreach (var (dot, pixels) in expected)
        {
            foreach (var offset in new[] { 0, 1 })
            {
                // Act
                var first = Restart(dot + offset, 0, distinguishReads: true);
                var second = Restart(dot + offset + 8, 0, distinguishReads: true);

                // Assert
                Assert.That(first[..8], Is.EqualTo(pixels), $"First tile at {dot + offset}");
                Assert.That(second[..8], Is.All.EqualTo(31));
                Assert.That(second[8..16], Is.EqualTo(pixels), $"Second tile at {dot + offset + 8}");
                Assert.That(second[16..24], Is.All.EqualTo(18));
            }
        }
    }

    [Test]
    public void background_restart_should_apply_a_late_address_load_only_to_pending_fetches()
    {
        // Arrange
        foreach (byte fine in new byte[] { 0, 3, 7 })
        {
            // Act
            var first = Restart(321, fine, reload: true);
            var second = Restart(329, fine, reload: true);

            // Assert
            Assert.That(first[..(8 - fine)], Is.All.EqualTo(13));
            Assert.That(first[(8 - fine)..(16 - fine)], Is.All.EqualTo(33));
            Assert.That(first[(16 - fine)..(24 - fine)], Is.All.EqualTo(49));
            Assert.That(first[(24 - fine)..(32 - fine)], Is.All.EqualTo(17));
            Assert.That(second[(8 - fine)..(16 - fine)], Is.All.EqualTo(13));
            Assert.That(second[(16 - fine)..(24 - fine)], Is.All.EqualTo(33));
            Assert.That(second[(24 - fine)..(32 - fine)], Is.All.EqualTo(17));
        }
    }

    [Test]
    public void background_restart_should_keep_fetched_names_across_blanking_and_reset_on_the_next_line()
    {
        // Arrange
        const int blankAt = 322;

        // Act
        var pixels = Restart(blankAt, 0, distinguishReads: true, interrupt: true);

        // Assert
        Assert.That(pixels[..8], Is.All.EqualTo(19));
        Assert.That(pixels[8..16], Is.All.EqualTo(31));
        Assert.That(pixels[16..24], Is.All.EqualTo(17));
        Assert.That(pixels[256..264], Is.All.EqualTo(17));
        Assert.That(pixels[264..272], Is.All.EqualTo(18));
    }
}
