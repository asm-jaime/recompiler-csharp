namespace NesRecompiler.Tests;

public sealed class CollectionMapperTests : BoardFixture
{
    [Test]
    public void d1038_should_decode_paired_and_repeated_program_tiles_and_dip_reads()
    {
        // Arrange
        var console = Start(59, 8, 8);
        console.Write(0x8053, 0);
        var paired = Banks(console);

        // Act
        console.Write(0x80BD, 0);
        var repeated = Banks(console);
        var pages = Pages(console);
        var character = Video(console, 0);
        console.Write(0x81BD, 4);

        // Assert
        Assert.That(paired, Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(repeated, Is.EqualTo(new[] { 6, 7, 6, 7 }));
        Assert.That(character, Is.EqualTo(40));
        Assert.That(pages, Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.Read(0x8000), Is.Zero);
    }

    [Test]
    public void mapper_235_should_select_small_banks_and_leave_absent_chips_open()
    {
        // Arrange
        var console = Start(235, 64, 0);
        console.Write(0x9C03, 0);
        var repeated = Banks(console);
        var pages = Pages(console);

        // Act
        console.Write(0x8100, 0x57);
        var open = console.Read(0x8000);
        console.Write(0x8010, 0);

        // Assert
        Assert.That(repeated, Is.EqualTo(new[] { 14, 15, 14, 15 }));
        Assert.That(pages, Is.EqualTo(new[] { 4, 4, 4, 4 }));
        Assert.That(open, Is.EqualTo(0x57));
        Assert.That(Banks(console), Is.EqualTo(new[] { 64, 65, 66, 67 }));
    }

    [Test]
    public void t262_should_lock_outer_selection_without_locking_inner_program()
    {
        // Arrange
        var console = Start(265, 64, 0);
        var start = Banks(console);
        console.Write(0xA122, 3);

        // Act
        console.Write(0x8080, 5);

        // Assert
        Assert.That(start, Is.EqualTo(new[] { 0, 1, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 90, 91, 94, 95 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void hpxx_should_switch_between_mmc3_and_locked_cnrom()
    {
        // Arrange
        var console = Start(260, 32, 32);
        console.Write(0x5000, 3);
        console.Write(0x5001, 24);
        console.Write(0x8000, 6);
        console.Write(0x8001, 5);
        var mapped = Banks(console);

        // Act
        console.Write(0x5002, 9);
        console.Write(0x5000, 0x87);
        console.Write(0x5001, 2);
        console.Write(0x8000, 6);

        // Assert
        Assert.That(mapped, Is.EqualTo(new[] { 53, 49, 62, 63 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 48, 49, 50, 51 }));
        Assert.That(Video(console, 0), Is.EqualTo(80));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void bs5_should_route_write_address_to_the_selected_prg_and_chr_slots()
    {
        // Arrange
        var console = Start(286, 8, 8);
        var before = Banks(console);

        // Act
        console.Write(0xA402, 0);
        console.Write(0xA813, 0);
        console.Write(0x8C14, 0);

        // Assert
        Assert.That(before, Is.EqualTo(new[] { 15, 15, 15, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 15, 15, 3, 15 }));
        Assert.That(Video(console, 0x1800), Is.EqualTo(40));
        Assert.That(Video(console, 0), Is.EqualTo(62));
    }

    [Test]
    public void mapper_51_should_switch_program_at_6000_and_fix_upper_banks_in_unrom_mode()
    {
        // Arrange
        var console = Start(51, 32, 0);
        var first = console.Read(0x6000);
        console.Write(0x6000, 0);

        // Act
        console.Write(0xC000, 0x12);
        var banks = Banks(console);
        var lower = console.Read(0x6000);
        console.Write(0x6000, 0x12);

        // Assert
        Assert.That(first, Is.EqualTo(35));
        Assert.That(banks, Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(lower, Is.EqualTo(47));
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_236_should_use_outer_selection_only_for_character_ram()
    {
        // Arrange
        var ram = Start(236, 32, 0);
        var rom = Start(236, 8, 8);

        // Act
        ram.Write(0x8022, 0);
        ram.Write(0xC025, 0);
        rom.Write(0x8003, 0);
        rom.Write(0xC036, 0);
        var repeated = Banks(rom);
        rom.Write(0xC012, 0);

        // Assert
        Assert.That(Banks(ram), Is.EqualTo(new[] { 40, 41, 42, 43 }));
        Assert.That(repeated, Is.EqualTo(new[] { 12, 13, 12, 13 }));
        Assert.That(Video(rom, 0), Is.EqualTo(24));
        Assert.That(rom.Read(0x800F), Is.EqualTo(4));
    }

    [Test]
    public void a65as_should_select_banked_or_paired_program_and_one_screen()
    {
        // Arrange
        var console = Start(285, 32, 0);
        console.Write(0x8000, 0xB3);
        var banked = Banks(console);
        var pages = Pages(console);

        // Act
        console.Write(0x8000, 0x49);

        // Assert
        Assert.That(banked, Is.EqualTo(new[] { 54, 55, 62, 63 }));
        Assert.That(pages, Is.EqualTo(new[] { 4, 4, 4, 4 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 16, 17, 18, 19 }));
    }

    [Test]
    public void mapper_63_should_remap_the_last_window_and_disconnect_the_first_half()
    {
        // Arrange
        var console = Start(63, 64, 0);
        console.Write(0x8823, 0);
        var banks = Banks(console);

        // Act
        console.Write(0x8300, 0x63);

        // Assert
        Assert.That(banks, Is.EqualTo(new[] { 16, 17, 18, 35 }));
        Assert.That(console.Read(0x8000), Is.EqualTo(0x63));
        Assert.That(console.Read(0xC000), Is.Zero);
    }

    [Test]
    public void mapper_261_should_decode_mode_program_and_character_from_address()
    {
        // Arrange
        var console = Start(261, 16, 16);

        // Act
        console.Write(0x8139, 0);
        var repeated = Banks(console);
        var character = Video(console, 0);
        console.Write(0x8140, 0);

        // Assert
        Assert.That(repeated, Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(character, Is.EqualTo(72));
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
    }

    [Test]
    public void ntd03_should_join_character_bits_and_repeat_odd_program_banks()
    {
        // Arrange
        var console = Start(290, 32, 32);

        // Act
        console.Write(0x96C3, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(Video(console, 0), Is.EqualTo(152));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void supervision_should_boot_from_the_menu_eprom_then_enable_inner_banks()
    {
        // Arrange
        var console = Start(53, 130, 0);
        var initialOffset = console.ProgramOffset(0x8000);

        // Act
        console.Write(0x6000, 0x31);
        console.Write(0x8000, 4);

        // Assert
        Assert.That(initialOffset, Is.EqualTo(0x200000));
        Assert.That(console.Read(0x6000), Is.EqualTo(31));
        Assert.That(Banks(console), Is.EqualTo(new[] { 24, 25, 30, 31 }));
    }

    [Test]
    public void gs2004_should_keep_the_extra_eight_kib_page_at_6000()
    {
        // Arrange
        var console = Start(283, 17, 0);
        var initial = Banks(console);

        // Act
        console.Write(0x8000, 0xF9);

        // Assert
        Assert.That(initial, Is.EqualTo(new[] { 28, 29, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(32));
    }
}
