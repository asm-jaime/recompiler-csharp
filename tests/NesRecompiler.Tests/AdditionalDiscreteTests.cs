using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class AdditionalDiscreteTests : BoardFixture
{
    [Test]
    public void mmc2_should_keep_three_fixed_banks_and_require_the_exact_left_latch_address()
    {
        // Arrange
        var console = Start(9, 8, 16);

        // Act
        console.Write(0xA000, 5);
        console.Write(0xB000, 3);
        console.Write(0xC000, 7);
        Video(console, 0x0FD9);
        var adjacent = Video(console, 0);
        Video(console, 0x0FD8);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 13, 14, 15 }));
        Assert.That(adjacent, Is.EqualTo(28));
        Assert.That(Video(console, 0x0000), Is.EqualTo(12));
    }

    [Test]
    public void cprom_should_switch_only_the_upper_half_of_character_ram()
    {
        // Arrange
        var console = Start(13, 2, 0);

        // Act
        Store(console, 0x0000, 0x61);
        console.Write(0x8000, 3);
        Store(console, 0x1000, 0x43);
        console.Write(0x8000, 1);
        Store(console, 0x1000, 0x27);
        console.Write(0x8000, 3);

        // Assert
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x61));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x43));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void pci556_should_decode_only_the_low_register_window()
    {
        // Arrange
        var console = Start(38, 8, 4);

        // Act
        console.Write(0x7001, 14);
        console.Write(0x6FFF, 0);
        console.Write(0x8000, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(24));
    }

    [Test]
    public void jf17_should_latch_banks_on_separate_rising_edges_and_resolve_conflicts()
    {
        // Arrange
        var console = WithConflicts(72, 8, 16);

        // Act
        console.Write(0x8123, 0x83);
        console.Write(0x8123, 0xC7);
        console.Write(0x8123, 0xC1);
        var first = Banks(console);
        console.Write(0x8123, 0);
        console.Write(0x8001, 0xFF);

        // Assert
        Assert.That(first, Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(56));
    }

    [Test]
    public void lrog017_should_combine_two_kib_of_rom_with_six_kib_of_ram()
    {
        // Arrange
        var console = WithConflicts(77, 16, 4);

        // Act
        console.Write(0x8123, 0x53);
        Store(console, 0x0800, 0xB3);
        Store(console, 0x1FFF, 0x36);
        Store(console, 0x0000, 0x77);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(10));
        Assert.That(Video(console, 0x0800), Is.EqualTo(0xB3));
        Assert.That(Video(console, 0x1FFF), Is.EqualTo(0x36));
        Assert.That(Pages(console), Is.EqualTo(new[] { 1, 2, 3, 4 }));
    }

    [Test]
    public void jf16_should_select_single_screen_and_split_prg_and_chr_bits()
    {
        // Arrange
        var console = WithConflicts(78, 8, 16, 1);

        // Act
        console.Write(0x8123, 0x6D);
        Store(console, 0x2000, 0x27);
        console.Write(0x8123, 0x65);
        Store(console, 0x2400, 0x31);
        console.Write(0x8123, 0x6D);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(48));
        Assert.That(Video(console, 0x2C00), Is.EqualTo(0x27));
    }

    [Test]
    public void jf16_submapper_three_should_use_vertical_and_horizontal_mirroring()
    {
        // Arrange
        var console = WithConflicts(78, 8, 16, 3);

        // Act
        console.Write(0x8123, 8);
        var vertical = Pages(console);
        console.Write(0x8123, 0);

        // Assert
        Assert.That(vertical, Is.EqualTo(new[] { 3, 4, 3, 4 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void sunsoft_89_should_use_the_high_bit_for_the_upper_character_half()
    {
        // Arrange
        var console = Start(89, 8, 16);

        // Act
        console.Write(0x8000, 0xBA);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 6, 7, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(80));
        Assert.That(Pages(console), Is.EqualTo(new[] { 4, 4, 4, 4 }));
    }

    [Test]
    public void oeka_kids_should_latch_the_nametable_row_for_the_lower_character_page()
    {
        // Arrange
        var console = WithConflicts(96, 8, 0);

        // Act
        console.Write(0x8123, 6);
        Video(console, 0x2200);
        Store(console, 0, 0x35);
        Store(console, 0x1000, 0x28);
        Video(console, 0x2100);
        Store(console, 0, 0x77);
        Video(console, 0x2200);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x35));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x28));
    }

    [Test]
    public void mapper_107_should_share_character_and_program_selection_bits()
    {
        // Arrange
        var console = Start(107, 8, 8);

        // Act
        console.Write(0x8000, 5);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(40));
    }

    [Test]
    public void bb_should_keep_the_top_program_fixed_while_banking_the_lower_rom()
    {
        // Arrange
        var console = Start(108, 8, 8);

        // Act
        console.Write(0x8000, 5);
        var page = Video(console, 0);
        console.Write(0x9000, 2);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(5));
        Assert.That(page, Is.EqualTo(40));
        Assert.That(Video(console, 0x0000), Is.Zero);
    }

    [Test]
    public void color_dreams_144_should_keep_the_rom_low_bit_during_a_bus_conflict()
    {
        // Arrange
        var console = WithConflicts(144, 8, 8);

        // Act
        console.Write(0x8123, 0x32);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(24));
    }

    [Test]
    public void subor_167_should_xor_outer_lines_and_reverse_paired_program_banks()
    {
        // Arrange
        var console = Start(167, 64, 0);

        // Act
        console.Write(0x8000, 16);
        console.Write(0xA000, 8);
        console.Write(0xC000, 6);
        console.Write(0xE000, 2);
        var backwards = Banks(console);
        console.Write(0xA000, 20);

        // Assert
        Assert.That(backwards, Is.EqualTo(new[] { 74, 75, 72, 73 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 62, 63, 8, 9 }));
    }

    [Test]
    public void racermate_should_switch_character_ram_and_acknowledge_its_periodic_irq()
    {
        // Arrange
        var console = Start(168, 4, 0);

        // Act
        console.Write(0x8000, 0x8F);
        Store(console, 0x1000, 0x66);
        console.Write(0x8000, 0x81);
        Store(console, 0x1000, 0x17);
        console.Write(0x8000, 0x8F);
        console.Write(0xC000, 0);
        Run(console, 1023);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xC000, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x66));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mapper_170_should_return_the_high_address_with_the_latched_bit()
    {
        // Arrange
        var console = Start(170, 2, 1);

        // Act
        console.Write(0x6502, 64);
        var set = console.Read(0x7777);
        console.Write(0x7000, 0);

        // Assert
        Assert.That(set, Is.EqualTo(0xF7));
        Assert.That(console.Read(0x7001), Is.EqualTo(0x70));
    }

    [Test]
    public void kaiser_7058_should_select_each_character_half_independently()
    {
        // Arrange
        var console = Start(171, 2, 8);

        // Act
        console.Write(0xF000, 5);
        console.Write(0xF080, 11);
        console.Write(0xE000, 3);

        // Assert
        Assert.That(Video(console, 0x0000), Is.EqualTo(20));
        Assert.That(Video(console, 0x1000), Is.EqualTo(44));
    }

    [Test]
    public void kaiser_7022_should_commit_bank_on_reset_vector_read_before_returning_data()
    {
        // Arrange
        var image = Image(175, 16, 16);
        image[16 + 5 * 16384 - 4] = 0x37;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        console.Write(0xA000, 4);
        var pending = Banks(console);
        var low = console.Read(0xFFFC);

        // Assert
        Assert.That(pending, Is.EqualTo(new[] { 0, 1, 0, 1 }));
        Assert.That(low, Is.EqualTo(0x37));
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 8, 9 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(32));
    }

    [Test]
    public void henggedianzi_177_should_use_bit_five_for_mirroring()
    {
        // Arrange
        var console = Start(177, 32, 0);

        // Act
        console.Write(0xFFFF, 0x23);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void unrom_180_should_fix_the_lower_half_and_switch_the_upper_half()
    {
        // Arrange
        var console = Start(180, 8, 0);

        // Act
        console.Write(0x8123, 5);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 10, 11 }));
    }

    [Test]
    public void study_box_should_expose_expansion_ram_and_switch_the_low_program()
    {
        // Arrange
        var console = Start(186, 16, 0);

        // Act
        console.Write(0x4201, 5);
        console.Write(0x4400, 0x21);
        console.Write(0x4FFF, 0x87);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 0, 1 }));
        Assert.That(console.Read(0x4202), Is.EqualTo(0x40));
        Assert.That(console.Read(0x4400), Is.EqualTo(0x21));
        Assert.That(console.Read(0x4FFF), Is.EqualTo(0x87));
    }

    [Test]
    public void bandai_karaoke_should_switch_between_the_main_and_expansion_rom()
    {
        // Arrange
        var console = WithConflicts(188, 16, 0);

        // Act
        console.Write(0x8123, 2);
        var expansion = Banks(console);
        console.Write(0x8123, 0x35);

        // Assert
        Assert.That(expansion, Is.EqualTo(new[] { 20, 21, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_190_should_fix_the_first_program_bank_and_allow_all_character_slots()
    {
        // Arrange
        var console = Start(190, 16, 16, 0);

        // Act
        console.Write(0xC000, 4);
        console.Write(0xA002, 9);
        console.Write(0xE003, 17);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 24, 25, 0, 1 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(18));
        Assert.That(Video(console, 0x1800), Is.EqualTo(34));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void ntdec_tc112_should_fix_upper_program_and_align_the_first_character_pair()
    {
        // Arrange
        var console = Start(193, 8, 16);

        // Act
        console.Write(0x6000, 11);
        console.Write(0x6001, 18);
        console.Write(0x6002, 31);
        console.Write(0x6003, 7);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 7, 13, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(10));
        Assert.That(Video(console, 0x0800), Is.EqualTo(12));
        Assert.That(Video(console, 0x1000), Is.EqualTo(18));
        Assert.That(Video(console, 0x1800), Is.EqualTo(30));
    }

    private DendyConsole WithConflicts(int mapper, int programBanks, int characterBanks, int? submapper = null)
    {
        var image = Image(mapper, programBanks, characterBanks, submapper);
        for (var bank = 0; bank < programBanks * 2; bank++)
        {
            image[16 + bank * 8192 + 0x123] = 0xFF;
        }
        return DendyConsole.PowerOn(NromCartridge.FromINes(image));
    }
}
