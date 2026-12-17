using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SpriteRestartTests
{
    private void WriteAt(DendyConsole console, int line, int dot, byte mask)
    {
        var cycle = DendyConsole.FirstFrameCycles + ((line + 21) * 341 + dot) / 3;
        while (console.Cycles < cycle - 1)
        {
            console.Read(0);
        }
        console.Write(0x2001, mask);
    }

    private DendyConsole Scene(byte[] sprites, bool tall = false, NromImage? cartridge = null)
    {
        var image = cartridge ?? new NromImage();
        var patterns = image.Bytes.AsSpan(image.Bytes.Length - 8192);
        patterns[16] = 0x84;
        patterns[17] = 0x40;
        patterns[25] = 0x04;
        patterns[32] = 0x20;
        patterns[4096 + 16 + 7] = 0x08;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        if (tall)
        {
            console.Write(0x2000, 0x20);
        }
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        console.Write(0x2007, 13);
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 21);
        console.Write(0x2007, 42);
        console.Write(0x2007, 33);
        console.Write(0x2007, 34);
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 29);
        console.Write(0x2007, 44);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2003, 0);
        foreach (var value in sprites)
        {
            console.Write(0x2004, value);
        }
        console.Write(0x2003, 0);
        WriteAt(console, 16, 50, 0x16);
        return console;
    }

    private byte[] Restart(DendyConsole console, int line = 37)
    {
        WriteAt(console, line, 61, 0x16);
        WriteAt(console, line + 1, 290, 0);
        return console.Pixels.Skip(line * 256).Take(256).ToArray();
    }

    [Test]
    public void sprite_restart_should_reuse_the_fetched_pattern_at_the_new_position()
    {
        // Arrange
        var console = Scene([24, 1, 0, 40, 36, 2, 1, 152]);
        WriteAt(console, 24, 310, 0);

        // Act
        var row = Restart(console);

        // Assert
        Assert.That(row[152..160], Is.EqualTo(new byte[] { 42, 13, 13, 13, 13, 42, 13, 13 }));
    }

    [Test]
    public void blanking_should_preserve_completed_planes_and_fill_missed_reads_only_in_started_slots()
    {
        // Arrange
        var console = Scene([23, 1, 0, 40, 23, 1, 64, 50, 36, 2, 1, 152, 36, 2, 1, 160]);

        // Act
        WriteAt(console, 24, 261, 0);
        var row = Restart(console);

        // Assert
        Assert.That(row[152..160], Is.EqualTo(new byte[] { 33, 34, 33, 33, 33, 33, 33, 33 }));
        Assert.That(row[160..168], Is.EqualTo(new byte[] { 13, 13, 42, 13, 13, 13, 13, 42 }));
    }

    [Test]
    public void blanking_before_both_planes_should_fill_the_started_slot()
    {
        // Arrange
        var console = Scene([23, 1, 0, 40, 36, 2, 1, 152]);

        // Act
        WriteAt(console, 24, 258, 0);
        var row = Restart(console);

        // Assert
        Assert.That(row[152..160], Is.All.EqualTo(34));
    }

    [Test]
    public void sprite_restart_should_use_the_empty_slot_palette_at_the_last_pixel()
    {
        // Arrange
        var console = Scene([24, 1, 0, 40]);

        // Act
        WriteAt(console, 24, 310, 0);
        var row = Restart(console);

        // Assert
        Assert.That(row[254], Is.EqualTo(13));
        Assert.That(row[255], Is.EqualTo(44));
    }

    [Test]
    public void sprite_restart_should_keep_the_flipped_bottom_row_of_a_tall_sprite()
    {
        // Arrange
        var console = Scene([24, 1, 0xC0, 40, 44, 2, 1, 152], true);

        // Act
        WriteAt(console, 24, 310, 0);
        var row = Restart(console, 45);

        // Assert
        Assert.That(row[152..160], Is.EqualTo(new byte[] { 13, 13, 13, 42, 13, 13, 13, 13 }));
    }

    [Test]
    public void sprite_evaluation_should_skip_the_partial_entry_after_blanking()
    {
        // Arrange
        var console = Scene([24, 1, 1, 120, 24, 1, 1, 144]);
        WriteAt(console, 21, 96, 0);

        // Act
        WriteAt(console, 24, 240, 0x16);
        WriteAt(console, 26, 290, 0);

        // Assert
        Assert.That(console.Pixels[25 * 256 + 120], Is.EqualTo(13));
        Assert.That(console.Pixels[25 * 256 + 144], Is.EqualTo(42));
        Assert.That(console.Pixels[26 * 256 + 121], Is.EqualTo(42));
    }

    [Test]
    public void sprite_restart_should_capture_the_fetched_tile_and_apply_its_override()
    {
        // Arrange
        var console = Scene([24, 1, 0, 40, 36, 2, 1, 152]);
        var samples = new List<TileSample>();
        console.TileSampled = samples.Add;
        var edited = new byte[8192];
        edited[16] = 0x20;
        console.Graphics.Sprites = edited;
        WriteAt(console, 24, 310, 0);

        // Act
        var row = Restart(console);

        // Assert
        Assert.That(row[152..160], Is.EqualTo(new byte[] { 13, 13, 42, 13, 13, 13, 13, 13 }));
        var sample = samples.Single(item => item.Y == 37);
        Assert.That(sample.Offset, Is.EqualTo(16));
        Assert.That(sample.Object, Is.EqualTo(1));
        Assert.That(sample.Left, Is.EqualTo(152));
        Assert.That(sample.Top, Is.EqualTo(37));
    }

    [Test]
    public void sprite_restart_should_preserve_a_bank_switch_between_pattern_planes()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        image.Bytes[image.ProgramStart + 32768 + 2048 + 24] = 1;
        var console = Scene([26, 1, 0, 40, 38, 2, 1, 152], cartridge: image);
        console.Write(0x8000, 0);
        console.Write(0x8001, 0);
        var cycle = DendyConsole.FirstFrameCycles + ((26 + 21) * 341 + 260) / 3;
        while (console.Cycles < cycle - 1)
        {
            console.Read(0);
        }

        // Act
        console.Write(0x8001, 2);
        WriteAt(console, 26, 310, 0);
        var row = Restart(console, 39);

        // Assert
        Assert.That(row[152..160], Is.EqualTo(new byte[] { 42, 13, 13, 13, 13, 42, 13, 33 }));
    }

    [Test]
    public void sprite_restart_should_test_zero_hit_with_original_pixels_even_when_hidden_by_an_edit()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes.AsSpan(image.ProgramStart + 16384, 8).Fill(255);
        var console = Scene([24, 1, 1, 152], cartridge: image);
        console.Graphics.Sprites = new byte[8192];
        WriteAt(console, 24, 310, 0);
        var before = console.Read(0x2002);

        // Act
        WriteAt(console, 29, 61, 0x1E);
        WriteAt(console, 29, 200, 0);
        var after = console.Read(0x2002);

        // Assert
        Assert.That(before & 0x40, Is.Zero);
        Assert.That(after & 0x40, Is.EqualTo(0x40));
        Assert.That(console.Pixels[29 * 256 + 152], Is.Not.EqualTo(42));
    }

    [Test]
    public void soft_reset_should_discard_sprite_planes_from_the_previous_frame()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[image.ProgramStart + 0x3FFD] = 0x80;
        new byte[] { 0x4C, 0, 0x80 }.CopyTo(image.Bytes, image.ProgramStart);
        var console = Scene([24, 1, 0, 40, 36, 2, 1, 152], cartridge: image);
        WriteAt(console, 24, 310, 0);
        var loop = new Loop();

        // Act
        console.ResetPressed = true;
        console.RunFrame(loop);
        console.RunFrame(loop);
        var target = console.Cycles + ((37 + 21) * 341 + 61) / 3;
        while (console.Cycles < target)
        {
            console.Read(0);
        }
        console.Write(0x2001, 0x16);
        console.RunFrame(loop);

        // Assert
        Assert.That(console.Pixels.Skip(37 * 256 + 152).Take(8), Is.All.EqualTo(13));
    }

    private sealed class Loop : IRecompiledProgram
    {
        public void Step(RecompiledMachine machine)
        {
            machine.JumpAbsolute(0x8000);
        }
    }
}
