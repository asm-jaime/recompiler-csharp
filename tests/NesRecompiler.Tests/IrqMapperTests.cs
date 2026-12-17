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
