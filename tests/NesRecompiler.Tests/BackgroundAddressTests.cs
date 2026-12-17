using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class BackgroundAddressTests
{
    [Test]
    public void background_address_write_should_latch_the_first_pattern_row_later_on_the_pre_render_line()
    {
        // Arrange
        var first = Scene(0, distinguishRows: true);
        var later = Scene(0, distinguishRows: true);

        // Act
        SetAddress(first, 29773, 0);
        SetAddress(later, 30114, 0);
        AdvanceTo(first, 29900);
        AdvanceTo(later, 30230);

        // Assert
        Assert.That(first.Pixels[..8], Is.All.EqualTo(0x16));
        Assert.That(later.Pixels[768..776], Is.All.EqualTo(0x26));
    }

    [Test]
    public void background_address_write_should_keep_the_tiles_fetched_on_the_previous_scanline()
    {
        // Arrange
        foreach (var (cycle, rowStart, tileStart) in new[] { (29772, 0, 8), (29774, 8, 8),
            (29775, 8, 16), (29777, 16, 24), (29779, 16, 24) })
        {
            var console = Scene(0);

            // Act
            SetAddress(console, cycle, 0);
            AdvanceTo(console, 29900);

            // Assert
            if (rowStart == 0)
            {
                Assert.That(console.Pixels[..8], Is.All.EqualTo(0x16));
            }
            else
            {
                Assert.That(console.Pixels[..8], Is.All.EqualTo(0x2A));
            }
            Assert.That(console.Pixels[tileStart..(tileStart + 8)], Is.All.EqualTo(0x26));
            Assert.That(console.Pixels[(tileStart + 8)..256], Is.All.EqualTo(0x16));
        }
    }

    [Test]
    public void background_address_write_should_resolve_the_row_increment_at_the_last_visible_dots()
    {
        // Arrange
        foreach (var (cycle, line, expected) in new[] { (29863, 1, 0x26), (29864, 1, 0x16),
            (29978, 2, 0x16), (30091, 3, 0x2A) })
        {
            var console = Scene(0, distinguishRows: true);
            if (line == 3)
            {
                console.Write(0x2005, 0);
                console.Write(0x2005, 1);
            }

            // Act
            SetAddress(console, cycle, 0);
            AdvanceTo(console, 30230);

            // Assert
            var start = line * 256;
            Assert.That(console.Pixels[start..(start + 8)], Is.All.EqualTo(expected));
        }
    }

    [Test]
    public void background_address_write_should_preserve_fetched_rows_and_tile_names_with_fine_scroll()
    {
        // Arrange
        foreach (var (cycle, rowStart, tileStart) in new[] { (29780, 19, 19), (29800, 75, 83),
            (29802, 83, 83), (29855, 243, 243), (29856, 243, 251) })
        {
            var console = Scene(5);

            // Act
            SetAddress(console, cycle, 0);
            AdvanceTo(console, 30000);

            // Assert
            Assert.That(console.Pixels[11..rowStart], Is.All.EqualTo(0x2A));
            if (rowStart < tileStart)
            {
                Assert.That(console.Pixels[rowStart..tileStart], Is.All.EqualTo(0x16));
            }
            var end = Math.Min(tileStart + 8, 256);
            Assert.That(console.Pixels[tileStart..end], Is.All.EqualTo(0x26));
            if (end < 256)
            {
                Assert.That(console.Pixels[end..256], Is.All.EqualTo(0x16));
            }
            Assert.That(console.Pixels[259..267], Is.All.EqualTo(0x26));
        }
    }

    [Test]
    public void background_address_write_should_select_the_attribute_between_name_and_pattern_fetches()
    {
        // Arrange
        foreach (var (cycle, color) in new[] { (29800, 0x16), (29801, 0x21) })
        {
            var console = Scene(0, 0x04);

            // Act
            SetAddress(console, cycle, 0);
            AdvanceTo(console, 29900);

            // Assert
            Assert.That(console.Pixels[80..88], Is.All.EqualTo(color));
            Assert.That(console.Pixels[88..96], Is.All.EqualTo(0x26));
        }
    }

    [Test]
    public void background_address_write_should_keep_both_splits_and_reload_the_final_column_on_the_next_line()
    {
        // Arrange
        var console = Scene(0);

        // Act
        SetAddress(console, 29800, 0);
        SetAddress(console, 29816, 31);
        AdvanceTo(console, 30000);

        // Assert
        Assert.That(console.Pixels[88..96], Is.All.EqualTo(0x26));
        Assert.That(console.Pixels[96..144], Is.All.EqualTo(0x16));
        Assert.That(console.Pixels[144..152], Is.All.EqualTo(0x26));
        Assert.That(console.Pixels[272..280], Is.All.EqualTo(0x26));
    }

    private DendyConsole Scene(byte scroll, byte attribute = 0, bool distinguishRows = false)
    {
        var image = new NromImage();
        var patterns = image.Bytes.AsSpan(image.ProgramStart + 16384);
        patterns[..2].Fill(0xFF);
        patterns[10..16].Fill(0xFF);
        if (distinguishRows)
        {
            patterns[3] = 0xFF;
        }
        patterns[16..32].Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 1);
        foreach (var color in new byte[] { 0x2A, 0x16, 0x26, 0, 0, 0x21 })
        {
            console.Write(0x2007, color);
        }
        console.Write(0x2006, 0x23);
        console.Write(0x2006, 0xC2);
        console.Write(0x2007, attribute);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 1);
        console.Write(0x2007, 1);
        console.Write(0x2005, scroll);
        console.Write(0x2005, 0);
        console.Write(0x2001, 0x0A);
        return console;
    }

    private void SetAddress(DendyConsole console, int cycle, byte column)
    {
        AdvanceTo(console, cycle - 7);
        console.Write(0x2006, 0x20);
        AdvanceTo(console, cycle - 1);
        console.Write(0x2006, column);
    }

    private void AdvanceTo(DendyConsole console, int cycle)
    {
        while (console.Cycles < cycle)
        {
            console.Read(0);
        }
    }
}
