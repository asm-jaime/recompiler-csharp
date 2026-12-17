using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class DendyConsoleTests
{
    [Test]
    public void background_table_write_should_preserve_prefetched_tiles_with_fine_scroll()
    {
        // Arrange
        foreach (var (cycle, scroll, start) in new[] { (29807, 0, 96), (29808, 7, 97), (29810, 5, 99) })
        {
            var console = BackgroundTableScene((byte)scroll);
            console.Write(0x2000, 0x10);

            // Act
            SwitchBackgroundTable(console, cycle, 0x3FF8, 0);

            // Assert
            Assert.That(console.Pixels[..start], Is.All.EqualTo(0x16));
            Assert.That(console.Pixels[start..256], Is.All.EqualTo(0x2A));
        }
    }

    [Test]
    public void background_table_write_should_select_the_first_two_tiles_on_the_previous_line()
    {
        // Arrange
        foreach (var (cycle, line, start) in new[] { (29774, 0, 8), (29890, 1, 8), (29891, 1, 16),
            (30001, 2, 0), (30115, 3, 8) })
        {
            var console = BackgroundTableScene(0);

            // Act
            SwitchBackgroundTable(console, cycle, 0x2000, 0x10);

            // Assert
            var row = console.Pixels[(line * 256)..((line + 1) * 256)];
            if (start > 0)
            {
                Assert.That(row[..start], Is.All.EqualTo(0x2A));
            }
            Assert.That(row[start..], Is.All.EqualTo(0x16));
        }
    }

    private DendyConsole BackgroundTableScene(byte scroll)
    {
        var image = new NromImage();
        var characters = image.ProgramStart + 16384;
        image.Bytes.AsSpan(characters, 8).Fill(0xFF);
        image.Bytes.AsSpan(characters + 0x1008, 8).Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 1);
        console.Write(0x2007, 0x2A);
        console.Write(0x2007, 0x16);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2005, scroll);
        console.Write(0x2005, 0);
        console.Write(0x2001, 0x0A);
        return console;
    }

    private void SwitchBackgroundTable(DendyConsole console, int cycle, ushort register, byte value)
    {
        while (console.Cycles < cycle - 1)
        {
            console.Read(0);
        }
        console.Write(register, value);
        while (console.Cycles < 30230)
        {
            console.Read(0);
        }
    }

    [Test]
    public void sprite_visibility_should_sample_the_delayed_mask_at_eight_pixel_boundaries()
    {
        // Arrange
        foreach (var (cycle, start, end) in new[] { (29921, 88, 104), (29922, 96, 112) })
        {
            var console = SpriteMaskScene(76);
            console.Write(0x2005, 3);
            console.Write(0x2005, 0);

            // Act
            ToggleSprites(console, cycle);

            // Assert
            var row = console.Pixels[256..512];
            Assert.That(row[76..start], Is.All.EqualTo(0x16));
            Assert.That(row[start..end], Is.All.EqualTo(0x2A));
            Assert.That(row[end..140], Is.All.EqualTo(0x16));
        }
    }

    [Test]
    public void sprite_zero_hit_should_require_both_visible_sprite_pixels_and_the_delayed_enable_bit()
    {
        // Arrange
        foreach (var (left, cycle, expected) in new[] { (85, 29921, 64), (86, 29921, 0), (104, 29922, 0), (105, 29922, 64) })
        {
            var console = SpriteMaskScene(left);

            // Act
            ToggleSprites(console, cycle);

            // Assert
            Assert.That(console.Read(0x2002) & 0x40, Is.EqualTo(expected), $"Sprite at {left}");
        }
    }

    private DendyConsole SpriteMaskScene(int left)
    {
        var image = new NromImage();
        image.Bytes.AsSpan(image.ProgramStart + 16384, 8).Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 1);
        console.Write(0x2007, 0x2A);
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0x11);
        console.Write(0x2007, 0x16);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        for (var offset = 0; offset < 64; offset += 8)
        {
            console.Write(0x2004, 0);
            console.Write(0x2004, 0);
            console.Write(0x2004, 0);
            console.Write(0x2004, (byte)(left + offset));
        }
        console.Write(0x2001, 0x1E);
        return console;
    }

    private void ToggleSprites(DendyConsole console, int cycle)
    {
        while (console.Cycles < cycle - 1)
        {
            console.Read(0);
        }
        console.Write(0x2001, 0x0E);
        while (console.Cycles < cycle + 5)
        {
            console.Read(0);
        }
        console.Write(0x2001, 0x1E);
        while (console.Cycles < 29945)
        {
            console.Read(0);
        }
    }

    [Test]
    public void background_visibility_should_change_two_dots_after_the_mask_write()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes.AsSpan(image.ProgramStart + 16384, 8).Fill(0xFF);
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x2006, 0x3F);
        console.Write(0x2006, 0);
        console.Write(0x2007, 0x0F);
        console.Write(0x2007, 0x2A);
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Write(0x2001, 0x0A);

        // Act
        foreach (var cycle in new[] { 29807, 29921, 30034 })
        {
            while (console.Cycles < cycle - 1)
            {
                console.Read(0);
            }
            console.Write(0x2001, 2);
            while (console.Cycles < cycle + 29)
            {
                console.Read(0);
            }
            console.Write(0x3FF9, 0x0A);
        }
        while (console.Cycles < 30125)
        {
            console.Read(0);
        }

        // Assert
        foreach (var (line, start) in new[] { (0, 85), (1, 86), (2, 84) })
        {
            var row = console.Pixels[(line * 256)..((line + 1) * 256)];
            Assert.That(row[..start], Is.All.EqualTo(0x2A));
            Assert.That(row[start..(start + 90)], Is.All.EqualTo(0x0F));
            Assert.That(row[(start + 90)..], Is.All.EqualTo(0x2A));
        }
    }

    [Test]
    public void grayscale_write_should_change_the_last_two_dots_of_the_write_cycle()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(new NromImage().Bytes);
        foreach (var mask in new byte[] { 0, 0x1E })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x2006, 0x3F);
            console.Write(0x2006, 0);
            console.Write(0x2007, 0x2A);
            console.Write(0x2006, 0x20);
            console.Write(0x2006, 0);
            console.Write(0x2001, mask);
            while (console.Cycles < 29806)
            {
                console.Read(0);
            }

            // Act
            console.Write(0x2001, (byte)(mask | 1));
            while (console.Cycles < 29812)
            {
                console.Read(0);
            }
            console.Write(0x3FF9, mask);
            console.Read(0);

            // Assert
            Assert.That(console.Cycles, Is.EqualTo(29814));
            Assert.That(console.Pixels[..81], Is.All.EqualTo(0x2A));
            Assert.That(console.Pixels[81..99], Is.All.EqualTo(0x20));
            Assert.That(console.Pixels[99..104], Is.All.EqualTo(0x2A));
        }
    }

    [Test]
    public void disabling_rendering_during_sprite_evaluation_should_advance_oam_address_once()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(new NromImage().Bytes);
        foreach (var (cycle, expected) in new[] { (30027, 0), (29800, 1), (29864, 1), (29978, 0) })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x2001, 0x18);
            while (console.Cycles < cycle - 1)
            {
                console.Read(0);
            }

            // Act
            console.Write(0x2001, 0);
            console.Write(0x2001, 0);
            console.Write(0x2004, 0x55);
            console.Write(0x2003, (byte)expected);

            // Assert
            Assert.That(console.Read(0x2004), Is.EqualTo(0x55), $"Rendering disabled at cycle {cycle}");
        }
    }

    [Test]
    public void instruction_hook_should_skip_the_interrupted_pc_during_nmi_entry()
    {
        // Arrange
        var image = new NromImage();
        new byte[] { 0xA9, 0x80, 0x8D, 0, 0x20, 0x4C, 5, 0x80, 0xE6, 2, 0x40 }.CopyTo(image.Bytes, 16);
        new byte[] { 8, 0x80, 0, 0x80 }.CopyTo(image.Bytes, 0x400A);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = new DendyConsole(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var hooks = 0;
        var jumps = 0;
        console.BeforeInstruction(5, (frame, pc, offset, ram, registers) => hooks++);
        console.Cpu.BusAccessed += access =>
        {
            if (access.Address == 0x8007)
            {
                jumps++;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(2), Is.EqualTo(1));
        Assert.That(hooks, Is.EqualTo(jumps));
    }

    [Test]
    public void dendy_power_on_should_match_the_observed_initial_universal_background()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Pixels, Is.All.EqualTo(9));
    }

    [Test]
    public void nmi_should_be_visible_to_a_poll_at_the_end_of_the_first_vblank_cycle()
    {
        // Arrange
        var console = ConsoleWithLoop();
        console.Write(0x2000, 0x80);
        while (console.Cycles < 27392)
        {
            console.Read(0);
        }

        // Act
        console.Read(0);
        var first = console.TakeNmi();
        console.Read(0);
        var second = console.TakeNmi();

        // Assert
        Assert.That(first, Is.True);
        Assert.That(second, Is.False);
    }

    [Test]
    public void dendy_bus_should_latch_pads_and_shift_in_ones_after_eight_reads()
    {
        // Arrange
        var console = ConsoleWithLoop();
        console.PlayerOne = 0xA5;
        console.PlayerTwo = 0x02;
        console.Write(0x4016, 1);
        var repeated = console.Read(0x4016) & 1;
        console.Write(0x4016, 0);
        console.PlayerOne = 0;

        // Act
        var first = Enumerable.Range(0, 10).Select(_ => console.Read(0x4016) & 1).ToArray();
        var second = Enumerable.Range(0, 3).Select(_ => console.Read(0x4017) & 1).ToArray();

        // Assert
        Assert.That(repeated, Is.EqualTo(1));
        Assert.That(first, Is.EqualTo(new[] { 1, 0, 1, 0, 0, 1, 0, 1, 1, 1 }));
        Assert.That(second, Is.EqualTo(new[] { 0, 1, 0 }));
    }

    [Test]
    public void dendy_status_read_at_vblank_should_clear_the_flag_and_suppress_nmi()
    {
        // Arrange
        var console = ConsoleWithLoop();
        console.Write(0x2000, 0x80);
        while (console.Cycles < 27392)
        {
            console.Read(0);
        }

        // Act
        var first = console.Read(0x2002);
        var second = console.Read(0x3FFA);
        console.Read(0);

        // Assert
        Assert.That(console.Frame, Is.EqualTo(1));
        Assert.That(first & 0x80, Is.EqualTo(0x80));
        Assert.That(second & 0x80, Is.Zero);
        Assert.That(console.TakeNmi(), Is.False);
    }

    [Test]
    public void nmi_should_interrupt_a_masked_cpu_and_return_to_the_loop_once_per_vblank()
    {
        // Arrange
        var image = new NromImage();
        byte[] bytes = [0xA9, 0x80, 0x8D, 0, 0x20, 0x4C, 5, 0x80, 0xE6, 2, 0x40];
        bytes.CopyTo(image.Bytes, 16);
        byte[] vectors = [8, 0x80, 0, 0x80];
        vectors.CopyTo(image.Bytes, 0x400A);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = new DendyConsole(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var clocks = new List<long>();
        console.Cpu.BusAccessed += access =>
        {
            if (access.Address == 0xFFFA)
            {
                clocks.Add(console.Cycles);
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(clocks, Has.Count.EqualTo(2));
        Assert.That(clocks[0], Is.InRange(27399, 27404));
        Assert.That(clocks[1] - clocks[0], Is.InRange(35462, 35466));
        Assert.That(console.Peek(2), Is.EqualTo(2));
        Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8005));
    }

    [Test]
    public void oam_dma_should_compare_both_write_phases_and_resume_cycles_with_neshawk()
    {
        // Arrange
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-oam.txt");
        var phases = File.ReadLines(path).Skip(1).Select(line => line.Split(' ').Select(long.Parse).ToArray());
        foreach (var phase in phases)
        {
            var load = phase[0] switch { 13 => (byte)0xA9, 14 => (byte)0xA5, _ => throw new InvalidDataException() };
            var cartridge = new InstructionFixture().Cartridge([load, 0, 0x8D, 0x14, 0x40, 0x4C, 5, 0x80]);
            var console = new DendyConsole(cartridge);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var trace = new List<BusAccess>();
            console.Cpu.BusAccessed += access => trace.Add(access with { Cycle = console.Cycles });

            // Act
            program.Step(console.Cpu);
            program.Step(console.Cpu);
            program.Step(console.Cpu);
            var writes = trace.Where(access => access.Address == 0x2004).ToArray();

            // Assert
            Assert.That(trace.Single(access => access.Address == 0x4014).Cycle, Is.EqualTo(phase[0]));
            Assert.That(writes, Has.Length.EqualTo(256));
            Assert.That(trace[(int)phase[0] - 7], Is.EqualTo(new BusAccess(phase[0] + 1, BusAccessKind.Read, 0x8005, 0x4C)));
            var referenceCycles = Enumerable.Range(0, 256).Select(index => phase[1] + 2 * index);
            Assert.That(writes.Select(write => write.Cycle - 1), Is.EqualTo(referenceCycles));
            Assert.That(writes[^1].Cycle, Is.EqualTo(phase[2] + 1));
            Assert.That(trace[^3], Is.EqualTo(new BusAccess(phase[3], BusAccessKind.Read, 0x8005, 0x4C)));
        }
    }

    [Test]
    public void oam_dma_should_wait_for_a_read_and_copy_all_256_bytes_with_wrapping()
    {
        // Arrange
        var console = ConsoleWithLoop();
        for (var index = 0; index < 256; index++)
        {
            console.Write((ushort)(0x200 + index), (byte)index);
        }
        console.Write(0x2003, 0x80);
        console.Write(0x4014, 2);
        var before = console.Cycles;

        // Act
        console.Cpu.JumpAbsolute(0x8000);
        var elapsed = console.Cycles - before;
        console.Write(0x2003, 0x7F);
        var last = console.Read(0x2004);
        console.Write(0x2003, 0x81);
        var second = console.Read(0x2004);

        // Assert
        Assert.That(elapsed, Is.EqualTo(516));
        Assert.That(last, Is.EqualTo(255));
        Assert.That(second, Is.EqualTo(1));
    }

    [Test]
    public void ppu_data_should_buffer_nametable_reads_and_mirror_palette_entries()
    {
        // Arrange
        var console = ConsoleWithLoop();
        SetAddress(console, 0x2000);
        console.Write(0x2007, 0x51);
        SetAddress(console, 0x3F10);
        console.Write(0x2007, 0x27);

        // Act
        SetAddress(console, 0x2400);
        var first = console.Read(0x2007);
        var next = console.Read(0x2007);
        SetAddress(console, 0x3F00);
        var color = console.Read(0x2007);

        // Assert
        Assert.That(first, Is.Zero);
        Assert.That(next, Is.EqualTo(0x51));
        Assert.That(color, Is.EqualTo(0x27));
    }

    [Test]
    public void rendered_background_should_use_chr_bits_and_attribute_palette_with_vertical_mirroring()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[6] = 1;
        image.Bytes[0x400D] = 0x80;
        image.Bytes[0x4010 + 16] = 0x80;
        new byte[] { 0x4C, 0, 0x80 }.CopyTo(image.Bytes, 16);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = new DendyConsole(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        SetAddress(console, 0x2800);
        console.Write(0x2007, 1);
        SetAddress(console, 0x23C0);
        console.Write(0x2007, 2);
        SetAddress(console, 0x3F09);
        console.Write(0x2007, 0x32);
        console.Write(0x2000, 0);
        console.Write(0x2005, 0);
        console.Write(0x2005, 0);
        console.Write(0x2001, 0x0A);

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Pixels[0], Is.EqualTo(0x32));
        Assert.That(console.Pixels[1], Is.Zero);
        Assert.That(console.Pixels[256], Is.Zero);
    }

    private void SetAddress(DendyConsole console, ushort address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
    }

    private DendyConsole ConsoleWithLoop()
    {
        return new DendyConsole(new InstructionFixture().Cartridge([0x4C, 0, 0x80]));
    }

    [Test]
    public void sprite_overflow_should_scan_diagonally_after_eight_sprites()
    {
        // Arrange
        var console = ConsoleWithLoop();
        for (var index = 0; index < 64; index++)
        {
            var y = (byte)255;
            if (index < 8)
            {
                y = 12;
            }
            console.Write(0x2004, y);
            console.Write(0x2004, 12);
            console.Write(0x2004, 0);
            console.Write(0x2004, 0);
        }
        console.Write(0x2001, 0x18);

        // Act
        while (console.Frame < 2)
        {
            console.Read(0);
        }

        // Assert
        Assert.That(console.Read(0x2002) & 0x20, Is.EqualTo(0x20));
    }

    [Test]
    public void ppu_status_should_lose_unrefreshed_low_bits_after_the_neshawk_decay_interval()
    {
        // Arrange
        var console = ConsoleWithLoop();
        console.Write(0x2000, 8);
        var initial = console.Read(0x2002);

        // Act
        while (console.Cycles < 1786900)
        {
            console.Read(0);
        }
        var after = console.Read(0x2002);

        // Assert
        Assert.That(initial & 31, Is.EqualTo(8));
        Assert.That(after & 31, Is.Zero);
    }

    [Test]
    public void forced_blanking_should_delay_palette_address_selection_but_not_data_increments()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        Convert.FromHexString("A93F8D0620A9018D0620A9228D0720A9338D07204C0080").CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

        // Act
        console.RunFrame(program);
        console.ResetPressed = true;
        console.RunFrame(program);
        var cold = console.Pixels[..100];
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(cold[..17], Is.All.EqualTo(0x33));
        Assert.That(cold[17..65], Is.All.EqualTo(1));
        Assert.That(cold[65..80], Is.All.EqualTo(0x22));
        Assert.That(cold[80..98], Is.All.EqualTo(0x33));
        Assert.That(console.Pixels[..99], Is.EqualTo(cold[1..]));
    }
}
