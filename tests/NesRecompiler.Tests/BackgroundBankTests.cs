using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BackgroundBankTests
{
    [Test]
    public void background_bank_write_should_keep_fetched_tiles_after_an_address_split()
    {
        // Arrange
        var console = Scene(5);
        var samples = new List<TileSample>();
        AdvanceTo(console, 51477);
        console.Write(0x2006, 0x0A);
        AdvanceTo(console, 51485);
        console.Write(0x2006, 0x80);
        console.TileSampled = samples.Add;

        // Act
        AdvanceTo(console, 51492);
        console.Write(0x8001, 2);
        AdvanceTo(console, 51580);

        // Assert
        var row = console.Pixels.AsSpan(191 * 256, 256).ToArray();
        Assert.That(row[..19], Is.All.EqualTo(0x2A));
        Assert.That(row[19..], Is.All.EqualTo(0x16));
        Assert.That(samples.Single(sample => sample.X == 18).Offset, Is.Zero);
        Assert.That(samples.Single(sample => sample.X == 19).Offset, Is.EqualTo(2048));
    }

    [Test]
    public void background_bank_write_between_pattern_reads_should_mix_planes_for_one_tile()
    {
        // Arrange
        var console = Scene(0);
        AdvanceTo(console, 51493);

        // Act
        console.Write(0x8001, 2);
        AdvanceTo(console, 51580);

        // Assert
        var row = console.Pixels.AsSpan(191 * 256, 256).ToArray();
        Assert.That(row[..24], Is.All.EqualTo(0x2A));
        Assert.That(row[24..32], Is.All.EqualTo(0x26));
        Assert.That(row[32..], Is.All.EqualTo(0x16));
    }

    [Test]
    public void background_bank_inversion_should_preserve_the_prefetched_low_plane()
    {
        // Arrange
        var console = Scene(0);
        AdvanceTo(console, 51256);

        // Act
        console.Write(0x8000, 0x80);
        AdvanceTo(console, 51350);

        // Assert
        var row = console.Pixels.AsSpan(189 * 256, 256).ToArray();
        Assert.That(row[..8], Is.All.EqualTo(0x26));
        Assert.That(row[8..], Is.All.EqualTo(0x16));
    }

    [Test]
    public void background_bank_write_should_split_the_last_scrolled_tile_and_reload_both_planes()
    {
        // Arrange
        var console = Scene(7);
        AdvanceTo(console, 51343);

        // Act
        console.Write(0x8001, 2);
        AdvanceTo(console, 51465);

        // Assert
        var row = console.Pixels.AsSpan(189 * 256, 512).ToArray();
        Assert.That(row[..249], Is.All.EqualTo(0x2A));
        Assert.That(row[249..256], Is.All.EqualTo(0x26));
        Assert.That(row[256..], Is.All.EqualTo(0x16));
    }

    private DendyConsole Scene(byte scroll)
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        var patterns = image.Bytes.AsSpan(image.ProgramStart + 32768);
        patterns[..8].Fill(0xFF);
        patterns[2056..2064].Fill(0xFF);
        patterns[4104..4112].Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        foreach (var color in new byte[] { 0x0F, 0x2A, 0x16, 0x26 })
        {
            console.Write(0x2007, color);
        }
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2005, scroll);
        console.Write(0x2005, 0);
        console.Write(0x2001, 0x0A);
        return console;
    }

    private void AdvanceTo(DendyConsole console, int cycle)
    {
        while (console.Cycles < cycle)
        {
            console.Read(0);
        }
    }
}
