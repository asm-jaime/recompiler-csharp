using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class IrqMapperTests
{
    private byte[] Image(int mapper, int programBanks, int characterBanks, bool vertical = false)
    {
        var image = new byte[16 + programBanks * 16384 + characterBanks * 8192];
        "NES\x1A"u8.CopyTo(image);
        image[4] = (byte)programBanks;
        image[5] = (byte)characterBanks;
        image[6] = (byte)(((mapper & 15) << 4) | (vertical switch { true => 1, false => 0 }));
        image[7] = (byte)(mapper & 0xF0);
        for (var bank = 0; bank < programBanks * 2; bank++)
        {
            image[16 + bank * 8192] = (byte)bank;
        }
        for (var page = 0; page < characterBanks * 8; page++)
        {
            image[16 + programBanks * 16384 + page * 1024] = (byte)page;
        }
        return image;
    }

    private DendyConsole Start(byte[] image)
    {
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        console.Write(0x4017, 0x40);
        return console;
    }

    private int Bank(DendyConsole console, ushort address) => console.ProgramOffset(address) >> 13;

    private int[] Banks(DendyConsole console) =>
        [Bank(console, 0x8000), Bank(console, 0xA000), Bank(console, 0xC000), Bank(console, 0xE000)];

    private byte Video(DendyConsole console, int address)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Read(0x2007);
        return console.Read(0x2007);
    }

    private void Store(DendyConsole console, int address, byte value)
    {
        console.Write(0x2006, (byte)(address >> 8));
        console.Write(0x2006, (byte)address);
        console.Write(0x2007, value);
    }

    private int[] Pages(DendyConsole console)
    {
        Store(console, 0x2000, 1);
        Store(console, 0x2400, 2);
        Store(console, 0x2800, 3);
        Store(console, 0x2C00, 4);
        return [Video(console, 0x2000), Video(console, 0x2400), Video(console, 0x2800), Video(console, 0x2C00)];
    }

    private void Run(DendyConsole console, int cycles)
    {
        for (var cycle = 0; cycle < cycles; cycle++)
        {
            console.Read(0);
        }
    }

    private (bool Before, bool After) Edge(DendyConsole console, int quiet)
    {
        Run(console, quiet);
        var before = console.IrqAsserted;
        console.Read(0);
        return (before, console.IrqAsserted);
    }

    [Test]
    public void mmc5_should_boot_from_the_last_bank_and_align_each_program_mode()
    {
        // Arrange
        var console = Start(Image(5, 16, 1));
        var resetBank = Bank(console, 0xE000);

        // Act
        console.Write(0x5114, 0x83);
        console.Write(0x5115, 0x87);
        console.Write(0x5116, 0x89);
        console.Write(0x5117, 14);
        var small = Banks(console);
        console.Write(0x5100, 2);
        var mixed = Banks(console);
        console.Write(0x5100, 1);
        var halves = Banks(console);
        console.Write(0x5100, 0);

        // Assert
        Assert.That(resetBank, Is.EqualTo(31));
        Assert.That(small, Is.EqualTo(new[] { 3, 7, 9, 14 }));
        Assert.That(mixed, Is.EqualTo(new[] { 6, 7, 9, 14 }));
        Assert.That(halves, Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
    }

    [Test]
    public void mmc5_should_share_protected_ram_between_low_and_high_windows()
    {
        // Arrange
        var console = Start(Image(5, 16, 1));
        console.Write(0x5113, 5);
        console.Write(0x5114, 5);

        // Act
        console.Write(0x6001, 1);
        var locked = console.Read(0x8001);
        console.Write(0x5102, 2);
        console.Write(0x5103, 1);
        console.Write(0x8001, 0x52);
        console.Write(0x5103, 0);
        console.Write(0x8001, 0);
        var shared = console.Read(0x6001);
        console.Write(0x5113, 1);
        console.Write(0x5114, 0x85);

        // Assert
        Assert.That(locked, Is.Zero);
        Assert.That(shared, Is.EqualTo(0x52));
        Assert.That(console.Read(0x6001), Is.Zero);
        Assert.That(console.Read(0x8000), Is.EqualTo(5));
    }

    [Test]
    public void mmc5_should_load_nes2_with_separate_work_and_save_ram()
    {
        // Arrange
        var image = Image(5, 16, 1);
        image[6] |= 2;
        image[7] = 8;
        image[10] = 0x99;

        // Act
        var console = Start(image);

        // Assert
        Assert.That(console.ProgramRam, Has.Length.EqualTo(65536));
        Assert.That(Bank(console, 0xE000), Is.EqualTo(31));
    }

    [Test]
    public void mmc5_should_select_character_pages_in_units_of_the_configured_size()
    {
        // Arrange
        var console = Start(Image(5, 16, 16));

        // Act
        console.Write(0x5127, 3);
        var whole = Video(console, 0x1C00);
        console.Write(0x5101, 1);
        console.Write(0x5123, 4);
        var half = Video(console, 0x0C00);
        console.Write(0x5101, 2);
        console.Write(0x5121, 9);
        var pair = Video(console, 0x0400);
        console.Write(0x5101, 3);
        console.Write(0x5120, 13);

        // Assert
        Assert.That(whole, Is.EqualTo(31));
        Assert.That(half, Is.EqualTo(19));
        Assert.That(pair, Is.EqualTo(19));
        Assert.That(Video(console, 0), Is.EqualTo(13));
    }

    [Test]
    public void mmc5_should_map_extended_ram_and_fill_tiles_into_separate_quadrants()
    {
        // Arrange
        var console = Start(Image(5, 16, 1));
        console.Write(0x5105, 0xE4);
        console.Write(0x5106, 0x38);
        console.Write(0x5107, 2);

        // Act
        var pages = Pages(console);
        var color = Video(console, 0x2FC0);
        console.Write(0x5104, 2);
        var fromVideo = console.Read(0x5C00);
        console.Write(0x5C00, 11);
        console.Write(0x5104, 3);
        console.Write(0x5C00, 12);
        var readOnly = console.Read(0x5C00);
        console.Write(0x5104, 0);

        // Assert
        Assert.That(pages, Is.EqualTo(new[] { 1, 2, 3, 0x38 }));
        Assert.That(color, Is.EqualTo(0xAA));
        Assert.That(fromVideo, Is.EqualTo(3));
        Assert.That(readOnly, Is.EqualTo(11));
        Assert.That(Video(console, 0x2800), Is.EqualTo(11));
    }

    [Test]
    public void mmc5_should_render_each_extended_tile_with_its_own_bank_and_palette()
    {
        // Arrange
        var image = Image(5, 16, 64);
        var patterns = 16 + 16 * 16384;
        image[patterns + 0x41000] = 0xFF;
        image[patterns + 0x42000] = 0xFF;
        var console = Start(image);
        var samples = new List<TileSample>();
        console.TileSampled = samples.Add;
        console.Write(0x5104, 2);
        console.Write(0x5C01, 0x81);
        console.Write(0x5C02, 0xC2);
        console.Write(0x5130, 1);

        // Act
        console.Write(0x5104, 1);
        console.Write(0x2001, 8);
        Run(console, DendyConsole.FirstFrameCycles + 2700);

        // Assert
        Assert.That(samples.Any(tile => tile is { X: 8, Y: 0, Offset: 0x41000, Palette: 2 }), Is.True);
        Assert.That(samples.Any(tile => tile is { X: 16, Y: 0, Offset: 0x42000, Palette: 3 }), Is.True);
    }

    [Test]
    public void mmc5_should_return_both_bytes_of_the_unsigned_product()
    {
        // Arrange
        var console = Start(Image(5, 16, 1));

        // Act
        console.Write(0x5205, 255);
        console.Write(0x5206, 254);

        // Assert
        Assert.That(console.Read(0x5205), Is.EqualTo(2));
        Assert.That(console.Read(0x5206), Is.EqualTo(253));
    }

    [Test]
    public void mmc5_should_latch_scanline_irq_until_status_is_read()
    {
        // Arrange
        var console = Start(Image(5, 16, 1));
        console.Write(0x5203, 3);
        console.Write(0x2001, 8);

        // Act
        Run(console, DendyConsole.FirstFrameCycles + 3000);
        var disabled = console.IrqAsserted;
        console.Write(0x5204, 0x80);
        var enabled = console.IrqAsserted;
        var status = console.Read(0x5204);
        var acknowledged = console.IrqAsserted;
        Run(console, 28000);

        // Assert
        Assert.That(disabled, Is.False);
        Assert.That(enabled, Is.True);
        Assert.That(status, Is.EqualTo(0xC0));
        Assert.That(acknowledged, Is.False);
        Assert.That(console.Read(0x5204), Is.Zero);
    }

    [Test]
    public void mapper116_should_retain_separate_vrc2_mmc3_and_mmc1_registers()
    {
        // Arrange
        var console = Start(Image(116, 16, 32));
        console.Write(0x8000, 3);
        console.Write(0xB000, 5);
        console.Write(0xB001, 1);

        // Act
        var vrc = Video(console, 0);
        console.Write(0x4100, 1);
        console.Write(0x8000, 6);
        console.Write(0x8001, 9);
        var mmc3 = Banks(console);
        console.Write(0x4101, 2);
        for (var bit = 0; bit < 5; bit++)
        {
            console.Write(0xE000, (byte)((5 >> bit) & 1));
            console.Read(0);
        }
        var mmc1 = Banks(console);
        console.Write(0x4100, 0);

        // Assert
        Assert.That(vrc, Is.EqualTo(0x15));
        Assert.That(mmc3, Is.EqualTo(new[] { 9, 29, 30, 31 }));
        Assert.That(mmc1, Is.EqualTo(new[] { 10, 11, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 3, 1, 30, 31 }));
        Assert.That(Video(console, 0), Is.EqualTo(0x15));
    }

    [Test]
    public void waixing164_should_combine_the_nibbles_of_the_32k_program_bank()
    {
        // Arrange
        var console = Start(Image(164, 64, 0));

        // Act
        var initial = Bank(console, 0x8000);
        console.Write(0x5100, 1);
        console.Write(0x5000, 2);

        // Assert
        Assert.That(initial, Is.EqualTo(60));
        Assert.That(Banks(console), Is.EqualTo(new[] { 72, 73, 74, 75 }));
    }

    [Test]
    public void waixing162_should_rewire_the_low_program_bits_by_mode()
    {
        // Arrange
        var console = Start(Image(162, 64, 0));
        console.Write(0x5000, 6);
        console.Write(0x5100, 2);
        console.Write(0x5200, 1);

        // Act
        console.Write(0x5300, 4);
        var odd = Bank(console, 0x8000);
        console.Write(0x5300, 1);

        // Assert
        Assert.That(odd, Is.EqualTo(92));
        Assert.That(Bank(console, 0x8000), Is.EqualTo(80));
    }

    [Test]
    public void mapper215_should_unscramble_mmc3_commands_and_override_the_program_window()
    {
        // Arrange
        var console = Start(Image(215, 64, 64));
        console.Write(0x5001, 1);
        console.Write(0x5007, 1);

        // Act
        console.Write(0xA000, 2);
        console.Write(0xC000, 5);
        var selected = Bank(console, 0x8000);
        console.Write(0x5000, 0x82);
        var mirrored = Banks(console);
        console.Write(0x5000, 0xA2);

        // Assert
        Assert.That(selected, Is.EqualTo(37));
        Assert.That(mirrored, Is.EqualTo(new[] { 36, 37, 36, 37 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 36, 37, 38, 39 }));
    }

    [Test]
    public void cnrom185_should_disable_character_output_after_a_conflicting_write()
    {
        // Arrange
        var image = Image(185, 2, 1);
        image[16] = 0xFF;
        image[17] = 0;
        image[16 + 32768] = 0xA4;
        var console = Start(image);

        // Act
        console.Write(0x8001, 1);
        var conflict = Video(console, 0);
        console.Write(0x8000, 1);
        var active = Video(console, 0);
        console.Write(0x8000, 0x13);

        // Assert
        Assert.That(conflict & 1, Is.EqualTo(1));
        Assert.That(active, Is.EqualTo(0xA4));
        Assert.That(Video(console, 0) & 1, Is.EqualTo(1));
    }

    [Test]
    public void mapper83_should_change_bank_sizes_and_fire_its_down_counter_once()
    {
        // Arrange
        var console = Start(Image(83, 32, 32));
        console.Write(0x5102, 17);
        console.Write(0x8000, 0x12);
        console.Write(0x8310, 4);

        // Act
        var paired = Video(console, 0x0400);
        var large = Banks(console);
        console.Write(0x8301, 7);
        console.Write(0x8313, 9);
        console.Write(0x8100, 0x80);
        console.Write(0x8200, 3);
        console.Write(0x8201, 0);
        var edge = Edge(console, 2);
        console.Write(0x8200, 0);

        // Assert
        Assert.That(console.Read(0x5102), Is.EqualTo(17));
        Assert.That(paired, Is.EqualTo(9));
        Assert.That(large, Is.EqualTo(new[] { 36, 37, 62, 63 }));
        Assert.That(Bank(console, 0xA000), Is.EqualTo(7));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(9));
        Assert.That(edge, Is.EqualTo((false, true)));
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void rambo1_should_rotate_three_program_banks_and_clock_irq_every_four_cycles()
    {
        // Arrange
        var console = Start(Image(64, 8, 8));
        console.Write(0x8000, 6);
        console.Write(0x8001, 3);
        console.Write(0x8000, 7);
        console.Write(0x8001, 4);

        // Act
        console.Write(0x8000, 0x4F);
        console.Write(0x8001, 9);
        console.Write(0x8000, 0x68);
        console.Write(0x8001, 13);
        console.Write(0xC000, 1);
        console.Write(0xE001, 0);
        console.Write(0xC001, 1);
        var edge = Edge(console, 8);
        console.Write(0xE000, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 9, 3, 4, 15 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(13));
        Assert.That(edge, Is.EqualTo((false, true)));
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void front_fareast_should_switch_both_banks_and_interrupt_on_counter_overflow()
    {
        // Arrange
        var console = Start(Image(6, 16, 8));

        // Act
        console.Write(0x8000, 0x16);
        var combined = Video(console, 0);
        console.Write(0x42FE, 0x90);
        console.Write(0x8000, 5);
        console.Write(0x4502, 0xFE);
        console.Write(0x4503, 0xFF);
        var edge = Edge(console, 1);
        console.Write(0x4501, 0);

        // Assert
        Assert.That(combined, Is.EqualTo(16));
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(Video(console, 0), Is.EqualTo(40));
        Assert.That(edge, Is.EqualTo((false, true)));
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void sunsoft4_should_map_character_rom_into_nametables_and_gate_work_ram()
    {
        // Arrange
        var console = Start(Image(68, 8, 32));
        console.Write(0x6000, 0x55);

        // Act
        console.Write(0x8000, 6);
        console.Write(0xC000, 3);
        console.Write(0xD000, 4);
        console.Write(0xE000, 0x11);
        console.Write(0xF000, 0x1B);
        var before = console.Read(0x6000);
        console.Write(0x6000, 0x42);

        // Assert
        Assert.That(before, Is.Zero);
        Assert.That(console.Read(0x6000), Is.EqualTo(0x42));
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(Video(console, 0), Is.EqualTo(12));
        Assert.That(Pages(console), Is.EqualTo(new[] { 131, 131, 132, 132 }));
    }

    [Test]
    public void mmc4_should_switch_each_pattern_latch_after_the_trigger_read()
    {
        // Arrange
        var console = Start(Image(10, 16, 16));
        console.Write(0xA000, 5);
        console.Write(0xB000, 2);
        console.Write(0xC000, 3);
        console.Write(0xD000, 4);
        console.Write(0xE000, 5);

        // Act
        var initial = Video(console, 0);
        Video(console, 0x0FDA);
        Video(console, 0x1FD8);
        var left = Video(console, 0);
        Video(console, 0x0FE8);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 30, 31 }));
        Assert.That(initial, Is.EqualTo(12));
        Assert.That(left, Is.EqualTo(8));
        Assert.That(Video(console, 0), Is.EqualTo(12));
        Assert.That(Video(console, 0x1000), Is.EqualTo(16));
    }

    [Test]
    public void mapper74_should_keep_two_writable_pattern_pages_separate_from_rom()
    {
        // Arrange
        var console = Start(Image(74, 16, 16));
        console.Write(0x8000, 0);
        console.Write(0x8001, 8);

        // Act
        Store(console, 0, 0xA1);
        Store(console, 0x0400, 0xA2);
        console.Write(0x8001, 6);
        Store(console, 0, 0xFF);
        var rom = Video(console, 0);
        console.Write(0x8001, 8);

        // Assert
        Assert.That(rom, Is.EqualTo(6));
        Assert.That(Video(console, 0), Is.EqualTo(0xA1));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0xA2));
    }

    [Test]
    public void daou_infosys_should_join_high_and_low_pattern_registers_and_change_mirroring()
    {
        // Arrange
        var image = Image(156, 8, 64);
        image[16 + 8 * 16384 + 259 * 1024] = 0xAF;
        var console = Start(image);

        // Act
        var initial = Pages(console);
        console.Write(0xC009, 3);
        console.Write(0xC00D, 1);
        console.Write(0xC010, 6);
        console.Write(0xC014, 1);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 4, 4, 4, 4 }));
        Assert.That(Video(console, 0x1400), Is.EqualTo(0xAF));
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper187_should_select_program_size_and_extend_the_paired_pattern_banks()
    {
        // Arrange
        var image = Image(187, 16, 64);
        image[16 + 16 * 16384 + 260 * 1024] = 0xA9;
        var console = Start(image);

        // Act
        console.Write(0x8000, 0);
        console.Write(0x8001, 4);
        console.Write(0x5000, 0x85);
        var half = Banks(console);
        console.Write(0x6000, 0xA5);

        // Assert
        Assert.That(half, Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0), Is.EqualTo(0xA9));
        Assert.That(console.Read(0x5000), Is.EqualTo(0x83));
    }

    [Test]
    public void namco163_should_bank_program_patterns_and_nametables()
    {
        // Arrange
        var console = Start(Image(19, 16, 32));

        // Act
        console.Write(0xE000, 5);
        console.Write(0xE800, 6);
        console.Write(0xF000, 7);
        console.Write(0xA800, 0x55);
        console.Write(0xC000, 0xE1);
        console.Write(0xC800, 0xE1);
        console.Write(0xD000, 0xE0);
        console.Write(0xD800, 0xE0);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 6, 7, 31 }));
        Assert.That(Video(console, 0x1400), Is.EqualTo(0x55));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void namco163_should_keep_sound_ram_and_gate_program_ram_writes()
    {
        // Arrange
        var console = Start(Image(19, 16, 32));

        // Act
        console.Write(0xF800, 0xC1);
        console.Write(0x4800, 0x12);
        console.Write(0x4800, 0x34);
        console.Write(0x6000, 0x99);
        var locked = console.Read(0x6000);
        console.Write(0xF800, 0x42);
        console.Write(0x6000, 0x77);
        console.Write(0x6800, 0x66);
        var second = console.Read(0x4800);

        // Assert
        Assert.That(locked, Is.Zero);
        Assert.That(console.Read(0x6000), Is.EqualTo(0x77));
        Assert.That(console.Read(0x6800), Is.Zero);
        Assert.That(second, Is.EqualTo(0x34));
    }

    [Test]
    public void namco163_should_count_cpu_cycles_up_to_7fff_then_hold_irq_until_written()
    {
        // Arrange
        var console = Start(Image(19, 16, 32));
        console.Write(0x5000, 0xF0);
        console.Write(0x5800, 0xFF);

        // Act
        var (before, after) = Edge(console, 14);
        var counter = console.Read(0x5000);
        console.Write(0x5000, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(counter, Is.EqualTo(0xFF));
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void bandai_fcg_should_bank_through_both_register_windows()
    {
        // Arrange
        var console = Start(Image(16, 16, 32));

        // Act
        console.Write(0x8008, 5);
        console.Write(0x6003, 9);
        console.Write(0x8009, 1);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 30, 31 }));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(9));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.Read(0x6000), Is.Zero);
    }

    [Test]
    public void bandai_fcg_should_assert_irq_one_cycle_after_the_counter_reaches_zero()
    {
        // Arrange
        var console = Start(Image(16, 16, 32));
        console.Write(0x800B, 10);
        console.Write(0x800C, 0);
        console.Write(0x800A, 1);

        // Act
        var (before, after) = Edge(console, 10);
        console.Write(0x800A, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void bandai_16_with_512k_program_and_character_ram_should_keep_save_writes_out_of_bank_registers()
    {
        // Arrange
        var console = Start(Image(16, 32, 0));
        console.Write(0x800D, 0x20);
        console.Write(0x8008, 3);

        // Act
        console.Write(0x6000, 1);
        console.Write(0x6008, 7);
        var before = Banks(console);
        console.Write(0x8000, 1);

        // Assert
        Assert.That(console.Read(0x6000), Is.EqualTo(1));
        Assert.That(console.Read(0x6008), Is.EqualTo(7));
        Assert.That(before, Is.EqualTo(new[] { 6, 7, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 38, 39, 62, 63 }));
    }

    [Test]
    public void bandai_153_should_take_the_outer_program_bit_from_pattern_registers()
    {
        // Arrange
        var console = Start(Image(153, 32, 0));

        // Act
        console.Write(0x8000, 1);
        console.Write(0x8008, 3);
        console.Write(0x800D, 0x20);
        console.Write(0x6000, 0x42);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 38, 39, 62, 63 }));
        Assert.That(console.ProgramRam[0], Is.EqualTo(0x42));
    }

    [Test]
    public void taito_tc0190_should_bank_program_patterns_and_mirroring()
    {
        // Arrange
        var console = Start(Image(33, 16, 32));

        // Act
        console.Write(0x8000, 0x45);
        console.Write(0x8001, 6);
        console.Write(0x8003, 3);
        console.Write(0xA002, 0x21);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 6, 30, 31 }));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(7));
        Assert.That(Video(console, 0x1800), Is.EqualTo(0x21));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void taito_tc0690_should_bank_like_tc0190_and_move_mirroring_to_e000()
    {
        // Arrange
        var console = Start(Image(48, 16, 32, vertical: true));

        // Act
        console.Write(0x8000, 0x45);
        console.Write(0x8002, 2);
        console.Write(0xA003, 0x33);
        var unchanged = Pages(console);
        console.Write(0xE000, 0x40);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 1, 30, 31 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(5));
        Assert.That(Video(console, 0x1C00), Is.EqualTo(0x33));
        Assert.That(unchanged, Is.EqualTo(new[] { 3, 4, 3, 4 }));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void taito_tc0690_should_delay_the_a12_irq_by_22_cycles()
    {
        // Arrange
        var console = Start(Image(48, 16, 32));
        console.Write(0xC000, 0xFF);
        console.Write(0xC001, 0);
        console.Write(0xC002, 0);
        console.Write(0x2006, 0x10);
        console.Write(0x2006, 0x00);

        // Act
        var (before, after) = Edge(console, 21);
        console.Write(0xC003, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void jaleco_ss88006_should_combine_nibbles_into_banks()
    {
        // Arrange
        var console = Start(Image(18, 16, 32));

        // Act
        console.Write(0x8000, 5);
        console.Write(0x8001, 1);
        console.Write(0x9000, 3);
        console.Write(0xA002, 3);
        console.Write(0xA003, 1);
        console.Write(0xF002, 2);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 21, 1, 3, 31 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0x13));
        Assert.That(pages, Is.EqualTo(new[] { 4, 4, 4, 4 }));
    }

    [Test]
    public void jaleco_ss88006_should_assert_irq_when_the_counter_decrements_to_zero()
    {
        // Arrange
        var console = Start(Image(18, 16, 32));
        console.Write(0xE000, 5);
        console.Write(0xE001, 0);
        console.Write(0xE002, 0);
        console.Write(0xE003, 0);
        console.Write(0xF000, 0);
        console.Write(0xF001, 1);

        // Act
        var (before, after) = Edge(console, 4);
        console.Write(0xF001, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void vrc4a_should_swap_program_mode_and_combine_pattern_nibbles()
    {
        // Arrange
        var console = Start(Image(21, 16, 32));

        // Act
        console.Write(0x8000, 7);
        console.Write(0xA000, 9);
        var normal = Banks(console);
        console.Write(0x9004, 2);
        console.Write(0xB000, 5);
        console.Write(0xB002, 1);
        console.Write(0x9000, 1);
        var pages = Pages(console);

        // Assert
        Assert.That(normal, Is.EqualTo(new[] { 7, 9, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 30, 9, 7, 31 }));
        Assert.That(Video(console, 0), Is.EqualTo(0x15));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void vrc4_should_count_every_cycle_in_cycle_mode_and_stop_after_acknowledge()
    {
        // Arrange
        var console = Start(Image(21, 16, 32));
        console.Write(0xF000, 0x0E);
        console.Write(0xF002, 0x0F);
        console.Write(0xF004, 0x06);

        // Act
        var (before, after) = Edge(console, 1);
        console.Write(0xF006, 0);
        Run(console, 300);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void vrc2a_should_drop_the_low_pattern_bit()
    {
        // Arrange
        var console = Start(Image(22, 16, 32));

        // Act
        console.Write(0x8000, 3);
        console.Write(0xC000, 6);
        console.Write(0xC002, 1);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(3));
        Assert.That(Video(console, 0x0800), Is.EqualTo(0x0B));
    }

    [Test]
    public void vrc2b_should_decode_registers_from_the_low_address_lines()
    {
        // Arrange
        var console = Start(Image(23, 16, 32));

        // Act
        console.Write(0xA000, 4);
        console.Write(0xB002, 3);
        console.Write(0xB003, 1);
        console.Write(0xE00C, 2);

        // Assert
        Assert.That(Bank(console, 0xA000), Is.EqualTo(4));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0x13));
        Assert.That(Video(console, 0x1C00), Is.EqualTo(0x20));
    }

    [Test]
    public void vrc4b_should_decode_swapped_address_lines()
    {
        // Arrange
        var console = Start(Image(25, 16, 32));

        // Act
        console.Write(0x8000, 3);
        console.Write(0xB001, 4);
        console.Write(0xB003, 1);
        console.Write(0xB008, 2);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(3));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0x14));
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x20));
    }

    [Test]
    public void vrc1_should_bank_program_and_extend_pattern_banks()
    {
        // Arrange
        var console = Start(Image(75, 8, 16));

        // Act
        console.Write(0x8000, 3);
        console.Write(0xA000, 4);
        console.Write(0xC000, 5);
        console.Write(0x9000, 3);
        console.Write(0xE000, 2);
        console.Write(0xF000, 5);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 3, 4, 5, 15 }));
        Assert.That(Video(console, 0), Is.EqualTo(0x12 * 4));
        Assert.That(Video(console, 0x1000), Is.EqualTo(5 * 4));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void vrc6a_should_bank_16k_8k_and_pattern_modes()
    {
        // Arrange
        var console = Start(Image(24, 16, 32));

        // Act
        console.Write(0x8000, 3);
        console.Write(0xC000, 9);
        console.Write(0xD001, 7);
        console.Write(0xE002, 0x22);
        console.Write(0xB003, 0xA4);
        var pages = Pages(console);
        console.Write(0x6000, 0x5A);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 9, 31 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(7));
        Assert.That(Video(console, 0x1800), Is.EqualTo(0x22));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.ProgramRam[0], Is.EqualTo(0x5A));
    }

    [Test]
    public void vrc6b_should_swap_the_two_low_address_lines()
    {
        // Arrange
        var console = Start(Image(26, 16, 32));

        // Act
        console.Write(0xD002, 9);
        console.Write(0xD001, 4);

        // Assert
        Assert.That(Video(console, 0x0400), Is.EqualTo(9));
        Assert.That(Video(console, 0x0800), Is.EqualTo(4));
    }

    [Test]
    public void vrc6_should_divide_cpu_cycles_into_scanlines()
    {
        // Arrange
        var console = Start(Image(24, 16, 32));
        console.Write(0xF000, 0xFF);
        console.Write(0xF001, 0x02);

        // Act
        var (before, after) = Edge(console, 113);
        console.Write(0xF002, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void vrc7_should_fold_address_line_4_into_line_3()
    {
        // Arrange
        var console = Start(Image(85, 16, 32));

        // Act
        console.Write(0x8000, 4);
        console.Write(0x8010, 6);
        console.Write(0x9000, 9);
        console.Write(0xA008, 13);
        console.Write(0xD010, 0x21);
        console.Write(0xE000, 0x81);
        var pages = Pages(console);
        console.Write(0x6000, 0x3C);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 6, 9, 31 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(13));
        Assert.That(Video(console, 0x1C00), Is.EqualTo(0x21));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.ProgramRam[0], Is.EqualTo(0x3C));
    }

    [Test]
    public void vrc7_should_count_cpu_cycles_from_the_reload_value()
    {
        // Arrange
        var console = Start(Image(85, 16, 32));
        console.Write(0xE008, 0xF0);
        console.Write(0xF000, 0x06);

        // Act
        var (before, after) = Edge(console, 15);
        console.Write(0xF008, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void jy_company_should_bank_program_patterns_and_rom_at_6000()
    {
        // Arrange
        var console = Start(Image(90, 32, 32));

        // Act
        console.Write(0xD000, 0x80 | 0x18 | 0x06);
        console.Write(0x8000, 5);
        console.Write(0x8001, 6);
        console.Write(0x8002, 7);
        console.Write(0x8003, 9);
        console.Write(0x9001, 0x13);
        console.Write(0xD001, 1);
        var pages = Pages(console);
        console.Write(0x5800, 12);
        console.Write(0x5801, 13);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 6, 7, 9 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(9));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0x13));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.Read(0x5800), Is.EqualTo(156));
    }

    [Test]
    public void jy_company_should_count_cpu_cycles_through_the_prescaler()
    {
        // Arrange
        var console = Start(Image(90, 32, 32));
        console.Write(0xC004, 0xFE);
        console.Write(0xC005, 0xFF);
        console.Write(0xC003, 0);
        console.Write(0xC001, 0x40);

        // Act
        var (before, after) = Edge(console, 1);
        console.Write(0xC002, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void sunsoft_fme7_should_bank_through_commands_and_map_rom_or_ram_at_6000()
    {
        // Arrange
        var console = Start(Image(69, 16, 32));

        // Act
        console.Write(0x8000, 9);
        console.Write(0xA000, 5);
        console.Write(0x8000, 2);
        console.Write(0xA000, 0x17);
        console.Write(0x8000, 8);
        console.Write(0xA000, 3);
        var rom = console.Read(0x6000);
        console.Write(0xA000, 0xC0);
        console.Write(0x6000, 0x77);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(5));
        Assert.That(Video(console, 0x0800), Is.EqualTo(0x17));
        Assert.That(rom, Is.EqualTo(3));
        Assert.That(console.Read(0x6000), Is.EqualTo(0x77));
    }

    [Test]
    public void sunsoft_fme7_should_assert_irq_when_the_counter_wraps()
    {
        // Arrange
        var console = Start(Image(69, 16, 32));
        console.Write(0x8000, 0x0E);
        console.Write(0xA000, 2);
        console.Write(0x8000, 0x0F);
        console.Write(0xA000, 0);
        console.Write(0x8000, 0x0D);
        console.Write(0xA000, 0x81);

        // Act
        var (before, after) = Edge(console, 2);
        console.Write(0xA000, 0);

        // Assert
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void taito_x1005_should_bank_through_7ef0_and_guard_its_ram()
    {
        // Arrange
        var console = Start(Image(80, 8, 32));

        // Act
        console.Write(0x7EFA, 5);
        console.Write(0x7EF0, 0x0A);
        console.Write(0x7EF2, 0x21);
        console.Write(0x7EF6, 1);
        var pages = Pages(console);
        console.Write(0x7F00, 0x11);
        var locked = console.Read(0x7F00);
        console.Write(0x7EF8, 0xA3);
        console.Write(0x7F00, 0x42);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(5));
        Assert.That(Video(console, 0x0400), Is.EqualTo(0x0B));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x21));
        Assert.That(pages, Is.EqualTo(new[] { 3, 4, 3, 4 }));
        Assert.That(locked, Is.EqualTo(0x7F));
        Assert.That(console.Read(0x7F00), Is.EqualTo(0x42));
    }

    [Test]
    public void taito_x1005_alternate_should_select_nametables_from_pattern_registers()
    {
        // Arrange
        var console = Start(Image(207, 8, 32));

        // Act
        console.Write(0x7EF0, 0x80);
        console.Write(0x7EF1, 0x80);
        console.Write(0x7EF6, 1);
        var pages = Pages(console);

        // Assert
        Assert.That(pages, Is.EqualTo(new[] { 4, 4, 4, 4 }));
    }

    [Test]
    public void taito_x1017_should_swap_pattern_halves_and_shift_program_banks()
    {
        // Arrange
        var console = Start(Image(82, 8, 32));

        // Act
        console.Write(0x7EFA, 5 << 2);
        console.Write(0x7EF0, 0x0B);
        console.Write(0x7EF2, 0x21);
        var normal = new[] { Video(console, 0x0400), Video(console, 0x1000) };
        console.Write(0x7EF6, 2);
        console.Write(0x7EF7, 0xCA);
        console.Write(0x6000, 0x31);

        // Assert
        Assert.That(Bank(console, 0x8000), Is.EqualTo(5));
        Assert.That(normal, Is.EqualTo(new[] { 0x0B, 0x21 }));
        Assert.That(Video(console, 0x1400), Is.EqualTo(0x0B));
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x21));
        Assert.That(console.Read(0x6000), Is.EqualTo(0x31));
    }

    [Test]
    public void irem_g101_should_swap_program_mode_and_bank_patterns()
    {
        // Arrange
        var console = Start(Image(32, 16, 32));

        // Act
        console.Write(0x8000, 3);
        console.Write(0xA000, 4);
        console.Write(0x9000, 3);
        console.Write(0xB005, 17);
        var pages = Pages(console);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 30, 4, 3, 31 }));
        Assert.That(Video(console, 0x1400), Is.EqualTo(17));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void irem_h3001_should_bank_and_fire_its_one_shot_irq()
    {
        // Arrange
        var console = Start(Image(65, 16, 32));
        console.Write(0x8000, 5);
        console.Write(0xC000, 7);
        console.Write(0xB003, 9);
        console.Write(0x9006, 3);
        console.Write(0x9005, 0);
        console.Write(0x9004, 0);
        console.Write(0x9003, 0x80);

        // Act
        var (before, after) = Edge(console, 2);
        console.Write(0x9003, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 1, 7, 31 }));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(9));
        Assert.That(before, Is.False);
        Assert.That(after, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void namco108_should_fix_the_upper_program_and_use_mmc3_style_patterns()
    {
        // Arrange
        var console = Start(Image(206, 8, 8));

        // Act
        console.Write(0x8000, 0xC6);
        console.Write(0x8001, 3);
        console.Write(0x8000, 0);
        console.Write(0x8001, 4);
        console.Write(0x8000, 2);
        console.Write(0x8001, 9);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 3, 1, 14, 15 }));
        Assert.That(new[] { Video(console, 0), Video(console, 0x0400) }, Is.EqualTo(new[] { 4, 5 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(9));
    }

    [Test]
    public void namco108_variants_should_split_patterns_and_select_nametables()
    {
        // Arrange
        var split = Start(Image(88, 8, 16));
        var screens = Start(Image(95, 8, 4));
        var wide = Start(Image(76, 8, 8));

        // Act
        split.Write(0x8000, 2);
        split.Write(0x8001, 1);
        split.Write(0x8000, 0);
        split.Write(0x8001, 0x44);
        screens.Write(0x8000, 0);
        screens.Write(0x8001, 0x20);
        screens.Write(0x8000, 1);
        screens.Write(0x8001, 0);
        wide.Write(0x8000, 2);
        wide.Write(0x8001, 5);

        // Assert
        Assert.That(Video(split, 0x1000), Is.EqualTo(0x41));
        Assert.That(Video(split, 0), Is.EqualTo(4));
        Assert.That(Pages(screens), Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(new[] { Video(wide, 0), Video(wide, 0x0400) }, Is.EqualTo(new[] { 10, 11 }));
    }

    [Test]
    public void namco108_154_should_pick_one_screen_from_bit_6_of_every_write()
    {
        // Arrange
        var console = Start(Image(154, 8, 16));

        // Act
        console.Write(0x8000, 0x40);

        // Assert
        Assert.That(Pages(console), Is.EqualTo(new[] { 4, 4, 4, 4 }));
    }
}
