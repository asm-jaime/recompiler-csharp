using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3Tests
{
    [Test]
    public void instruction_hook_should_follow_the_physical_bank_when_the_cpu_address_is_reused()
    {
        // Arrange
        var image = Image();
        image[16] = 0x60;
        image[16 + 8192] = 0x60;
        new byte[] { 0xA9, 6, 0x8D, 0, 0x80, 0x20, 0, 0x80, 0x85, 2,
            0xA9, 1, 0x8D, 1, 0x80, 0x20, 0, 0x80, 0x85, 3, 0x4C, 20, 0xE0 }.CopyTo(image, 16 + 24576);
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var calls = new List<(int, int)>();
        console.BeforeInstruction(8192, (frame, pc, offset, ram, registers) =>
        {
            calls.Add((pc, offset));
            registers[0] = 42;
        });

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(calls, Is.EqualTo(new[] { (0x8000, 8192) }));
        Assert.That(console.Peek(2), Is.EqualTo(6));
        Assert.That(console.Peek(3), Is.EqualTo(42));
    }

    private byte[] Image()
    {
        var image = new byte[16 + 32768 + 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 2;
        image[5] = 1;
        image[6] = 0x40;
        Array.Fill(image, (byte)2, 16, 32768);
        image[16 + 0x7FFC] = 0;
        image[16 + 0x7FFD] = 0xE0;
        for (var bank = 0; bank < 8; bank++)
        {
            image[16 + 32768 + bank * 1024] = (byte)bank;
        }
        return image;
    }

    [Test]
    public void operand_across_bank_boundary_should_follow_the_second_slot()
    {
        // Arrange
        var image = Image();
        image[16 + 8191] = 0xA9;
        image[16] = 42;
        image[16 + 8192] = 96;
        new byte[] { 0x4C, 0xFF, 0x9F }.CopyTo(image, 16 + 24576);
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        console.Write(0x8000, 7);
        console.Write(0x8001, 1);

        // Act
        program.Step(console.Cpu);
        program.Step(console.Cpu);

        // Assert
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0xA001));
        Assert.That(console.Cpu.Accumulator, Is.EqualTo(96));
    }

    [Test]
    public void bank_switch_should_select_different_code_at_the_same_cpu_address()
    {
        // Arrange
        var image = Image();
        new byte[] { 0xA9, 42, 0x60 }.CopyTo(image, 16);
        new byte[] { 0xA9, 96, 0x60 }.CopyTo(image, 16 + 8192);
        new byte[] { 0xA9, 6, 0x8D, 0, 0x80, 0x20, 0, 0x80, 0x85, 2,
            0xA9, 1, 0x8D, 1, 0x80, 0x20, 0, 0x80, 0x85, 3, 0x4C, 20, 0xE0 }.CopyTo(image, 16 + 24576);
        var cartridge = NromCartridge.FromINes(image);

        // Act
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var console = DendyConsole.PowerOn(cartridge);
        var other = DendyConsole.PowerOn(cartridge);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(2), Is.EqualTo(42));
        Assert.That(console.Peek(3), Is.EqualTo(96));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(8192));
        Assert.That(other.ProgramOffset(0x8000), Is.Zero);
    }

    [Test]
    public void power_on_should_map_the_second_program_page_at_a000_until_register_seven_changes()
    {
        // Arrange
        var image = Image();
        image[16] = 0x11;
        image[16 + 8192] = 0x22;
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        var initial = console.Read(0xA000);
        console.Write(0x8000, 7);
        var selected = console.ProgramOffset(0xA000);
        console.Write(0x8001, 0);

        // Assert
        Assert.That(cartridge.ProgramOffset(0x8000), Is.Zero);
        Assert.That(cartridge.ProgramOffset(0xA000), Is.EqualTo(8192));
        Assert.That(cartridge.Read(0xA000), Is.EqualTo(0x22));
        Assert.That(initial, Is.EqualTo(0x22));
        Assert.That(selected, Is.EqualTo(8192));
        Assert.That(console.Read(0xA000), Is.EqualTo(0x11));
    }

    [Test]
    public void power_on_should_map_chr_rom_pages_in_order_until_inverted()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));

        // Act
        var initial = ReadPatternPages(console);
        console.Write(0x8000, 0x86);
        var inverted = ReadPatternPages(console);

        // Assert
        Assert.That(initial, Is.EqualTo(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
        Assert.That(inverted, Is.EqualTo(new byte[] { 4, 5, 6, 7, 0, 1, 2, 3 }));
    }

    [Test]
    public void power_on_should_keep_chr_ram_pages_distinct_before_bank_selection()
    {
        // Arrange
        var image = Image()[..(16 + 32768)];
        image[5] = 0;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        for (var page = 0; page < 8; page++)
        {
            console.Write(0x2006, (byte)(page * 4));
            console.Write(0x2006, 0);
            console.Write(0x2007, (byte)(0x20 + page));
        }
        var initial = ReadPatternPages(console);
        console.Write(0x8000, 2);
        console.Write(0x8001, 7);
        var switched = ReadPatternPages(console);

        // Assert
        Assert.That(initial, Is.EqualTo(new byte[] { 32, 33, 34, 35, 36, 37, 38, 39 }));
        Assert.That(switched, Is.EqualTo(new byte[] { 32, 33, 34, 35, 39, 37, 38, 39 }));
    }

    private byte[] ReadPatternPages(DendyConsole console)
    {
        var values = new byte[8];
        for (var page = 0; page < values.Length; page++)
        {
            console.Write(0x2006, (byte)(page * 4));
            console.Write(0x2006, 0);
            console.Read(0x2007);
            values[page] = console.Read(0x2007);
        }
        return values;
    }

    [Test]
    public void bank_modes_should_swap_fixed_prg_and_invert_paired_chr_pages()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));

        // Act
        console.Write(0x8000, 0xC0);
        console.Write(0x8001, 7);
        console.Write(0x2006, 0x14);
        console.Write(0x2006, 0);
        console.Read(0x2007);

        // Assert
        Assert.That(console.Read(0x2007), Is.EqualTo(7));
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(16384));
        Assert.That(console.ProgramOffset(0xC000), Is.Zero);
    }

    [Test]
    public void palette_selection_and_writes_should_leave_mmc3_a12_unchanged_until_an_external_address()
    {
        // Arrange
        foreach (var page in new byte[] { 0x10, 0x30, 0x3E })
        {
            var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));
            console.Write(0x4017, 0x40);
            console.Write(0xC000, 0);
            console.Write(0xC001, 0);
            console.Write(0xE001, 0);

            // Act
            console.Write(0x2006, 0x3F);
            console.Write(0x2006, 1);
            var selected = console.IrqAsserted;
            console.Write(0x2007, 0x27);
            var written = console.IrqAsserted;
            console.Write(0x2006, page);
            console.Write(0x2006, 1);
            var external = console.IrqAsserted;
            console.Write(0xE000, 0);
            console.Write(0xE001, 0);
            console.Write(0x2006, 0x3F);
            console.Write(0x2006, 1);
            console.Read(0);
            console.Read(0);
            console.Read(0);
            console.Write(0x2006, page);
            console.Write(0x2006, 1);

            // Assert
            Assert.That(selected, Is.False);
            Assert.That(written, Is.False);
            Assert.That(external, Is.True);
            Assert.That(console.IrqAsserted, Is.False);
        }
    }

    [Test]
    public void rendering_should_reload_count_down_then_assert_irq_until_acknowledged()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));
        console.Write(0x4017, 0x40);
        console.Write(0xC000, 2);
        console.Write(0xC001, 0);
        console.Write(0xE001, 0);
        console.Write(0x2000, 8);
        console.Write(0x2001, 24);

        // Act
        while (console.Cycles < DendyConsole.FirstFrameCycles + 2500)
        {
            console.Read(0);
        }
        var early = console.IrqAsserted;
        for (var cycle = 0; cycle < 140; cycle++)
        {
            console.Read(0);
        }
        var triggered = console.IrqAsserted;
        console.Write(0xE000, 0);

        // Assert
        Assert.That(early, Is.False);
        Assert.That(triggered, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mmc3_should_start_with_vertical_nametables_until_the_first_mirroring_write()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));
        foreach (byte page in new byte[] { 0x20, 0x24 })
        {
            console.Write(0x2006, page);
            console.Write(0x2006, 0);
            console.Write(0x2007, page);
        }

        // Act
        console.Write(0x2006, 0x20);
        console.Write(0x2006, 0);
        console.Read(0x2007);
        var first = console.Read(0x2007);
        console.Write(0xA000, 1);
        console.Write(0x2006, 0x24);
        console.Write(0x2006, 0);
        console.Read(0x2007);
        var mirrored = console.Read(0x2007);

        // Assert
        Assert.That(first, Is.EqualTo(0x20));
        Assert.That(mirrored, Is.EqualTo(first));
    }

    [Test]
    public void mmc3_sprite_table_irq_should_match_the_dendy_acknowledgement_cycle()
    {
        // Arrange
        var image = Image();
        byte[] setup = [0x78, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 8, 0x8D, 0, 0x20,
            0xA9, 0x18, 0x8D, 1, 0x20, 0xA9, 0x37, 0x8D, 0, 0xC0, 0x8D, 1, 0xC0,
            0x8D, 1, 0xE0, 0x58, 0xEA, 0xEA, 0x4C, 0x1E, 0xE0];
        setup.CopyTo(image, 16 + 24576);
        new byte[] { 0x8D, 0, 0xE0, 0x40 }.CopyTo(image, 16 + 24832);
        image[16 + 32766] = 0;
        image[16 + 32767] = 0xE1;
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        long acknowledged = 0;
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Address: 0xE000, Kind: BusAccessKind.Write })
            {
                acknowledged = console.Cycles;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(acknowledged, Is.EqualTo(36016));
    }

    [Test]
    public void switching_to_tall_sprites_should_reuse_the_last_visible_scanlines_selected_tiles_for_the_mmc3_irq()
    {
        // Arrange
        var cases = new (byte PreviousControl, byte SpriteByte, long Acknowledged)[]
        {
            (0x00, 0xF1, 66935),
            (0x08, 0xE0, 66935),
            (0x28, 0xE0, 67049),
            (0x28, 0xE1, 66935),
            (0x00, 0x00, 68753)
        };
        foreach (var example in cases)
        {
            var image = Image();
            byte[] setup = [0x78, 0xA9, 0x40, 0x8D, 0x17, 0x40, 0xA9, 0, 0x8D, 3, 0x20,
                0xA2, 0, 0xA9, example.SpriteByte, 0x8D, 4, 0x20, 0xE8, 0xD0, 0xFA,
                0xA9, example.PreviousControl, 0x8D, 0, 0x20, 0xA9, 8, 0x8D, 1, 0x20,
                0x2C, 2, 0x20, 0x10, 0xFB, 0x2C, 2, 0x20, 0x10, 0xFB,
                0xA9, 0x28, 0x8D, 0, 0x20, 0xA9, 0x0F, 0x8D, 0, 0xC0, 0x8D, 1, 0xC0,
                0x8D, 1, 0xE0, 0x58, 0xEA, 0xEA, 0x4C, 0x3C, 0xE0];
            setup.CopyTo(image, 16 + 24576);
            new byte[] { 0x8D, 0, 0xE0, 0x40 }.CopyTo(image, 16 + 24832);
            image[16 + 32766] = 0;
            image[16 + 32767] = 0xE1;
            var cartridge = NromCartridge.FromINes(image);
            var console = DendyConsole.PowerOn(cartridge);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            long acknowledged = 0;
            console.Cpu.BusAccessed += access =>
            {
                if (access is { Address: 0xE000, Kind: BusAccessKind.Write })
                {
                    acknowledged = console.Cycles;
                }
            };

            // Act
            console.RunFrame(program);
            console.RunFrame(program);
            console.RunFrame(program);

            // Assert
            Assert.That(acknowledged, Is.EqualTo(example.Acknowledged), example.ToString());
        }
    }

    [Test]
    public void tall_sprites_using_only_lower_patterns_should_delay_the_mmc3_irq()
    {
        // Arrange
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(Image()));
        console.Write(0x4017, 0x40);
        console.Write(0x2000, 0x28);
        console.Write(0x2001, 0x18);
        console.Write(0xC000, 0x37);
        console.Write(0xC001, 0x37);
        console.Write(0xE001, 0x37);

        // Act
        while (console.Cycles < 37936)
        {
            console.Read(0);
        }
        var before = console.IrqAsserted;
        console.Read(0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(console.IrqAsserted, Is.True);
    }
}
