using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SpriteDataTests
{
    [Test]
    public void sprite_data_should_follow_clear_evaluation_and_fetch_on_a_visible_line()
    {
        // Arrange
        var console = SpriteScene(0x18, 0, 2, 9);
        int[] cycles =
        [
            38894, 39010, 39186, 39194, 39238, 39350, 39378, 39398, 39434, 39578,
            39582, 39626, 39662, 39690, 39762, 74359, 74371, 74423, 74635, 74671
        ];

        // Act
        var reads = ReadSprites(console, cycles);

        // Assert
        byte[] expected =
        [
            0xFF, 0x50, 0x10, 0xFF, 0x91, 0x10, 0xB2, 0x50, 0xFF, 0x81,
            0x52, 0x50, 0x50, 0x50, 0xCF, 0x10, 0x9A, 0x81, 0x91, 0x50
        ];
        Assert.That(reads, Is.EqualTo(expected));
    }

    [Test]
    public void sprite_data_should_scan_diagonally_after_eight_matches_and_repeat_the_overflow_entry()
    {
        // Arrange
        var console = SpriteScene(0x08, 0, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20);
        int[] cycles = [38922, 39034, 39038, 39150, 39262, 39266, 39378, 39490, 39494, 39602, 39718];

        // Act
        var reads = ReadSprites(console, cycles);

        // Assert
        byte[] expected = [0x50, 0x9F, 0x24, 0x50, 0x20, 0x81, 0x50, 0x81, 0x50, 0x5E, 0x62];
        Assert.That(reads, Is.EqualTo(expected));
    }

    [Test]
    public void sprite_data_should_retain_direct_addressing_while_rendering_is_off()
    {
        // Arrange
        var console = SpriteScene(0, 0, 2, 9);
        console.Write(0x2003, 9);

        // Act
        var reads = ReadSprites(console, [38894, 39378, 39762]);

        // Assert
        Assert.That(reads, Is.All.EqualTo(0x12));
    }

    private DendyConsole SpriteScene(byte mask, params int[] visible)
    {
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(new NromImage().Bytes));
        for (var index = 0; index < 64; index++)
        {
            var top = 0x90 + index;
            if (visible.Contains(index))
            {
                top = 80;
            }
            console.Write(0x2004, (byte)top);
            console.Write(0x2004, (byte)(0x10 + index));
            console.Write(0x2004, 0x81);
            console.Write(0x2004, (byte)(0x50 + index));
        }
        console.Write(0x2001, mask);
        return console;
    }

    private byte[] ReadSprites(DendyConsole console, int[] cycles)
    {
        var result = new List<byte>();
        foreach (var cycle in cycles)
        {
            while (console.Cycles < cycle - 1)
            {
                console.Read(0);
            }
            result.Add(console.Read(0x2004));
        }
        return result.ToArray();
    }
}
