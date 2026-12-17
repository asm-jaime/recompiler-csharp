namespace NesRecompiler.Tests;

public sealed class ExtendedMmc3Tests : BoardFixture
{
    [Test]
    public void mapper_14_should_change_between_vrc_nibbles_and_mmc3_registers()
    {
        // Arrange
        var console = Start(14, 16, 64);

        // Act
        console.Write(0x8000, 4);
        console.Write(0xA000, 6);
        console.Write(0xB002, 7);
        console.Write(0xB003, 3);
        var vrc = Banks(console);
        var character = Video(console, 0x0400);
        console.Write(0xA131, 2);
        console.Write(0x8000, 6);
        console.Write(0x8001, 12);

        // Assert
        Assert.That(vrc, Is.EqualTo(new[] { 4, 6, 30, 31 }));
        Assert.That(character, Is.EqualTo(55));
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 1, 30, 31 }));
    }

    [Test]
    public void mapper_121_should_translate_protection_reads_and_reverse_extended_bank_bits()
    {
        // Arrange
        var console = Start(121, 16, 32);

        // Act
        console.Write(0x5100, 2);
        var value = console.Read(0x5400);
        console.Write(0x8001, 12);
        console.Write(0x8003, 40);
        console.Write(0x8001, 8);
        console.Write(0x8003, 42);
        console.Write(0x8001, 4);

        // Assert
        Assert.That(value, Is.EqualTo(0x42));
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 8, 4, 0 }));
    }

    [Test]
    public void mapper_126_should_lock_the_group_and_repeat_a_selected_pair()
    {
        // Arrange
        var console = Start(126, 128, 128);

        // Act
        console.Write(0x6000, 0x43);
        console.Write(0x6002, 3);
        console.Write(0x8000, 6);
        console.Write(0x8001, 4);
        console.Write(0x6003, 0x91);
        console.Write(0x6000, 0);
        console.Write(0x6003, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 52, 53, 52, 53 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(24));
    }

    [Test]
    public void mapper_197_submapper_two_should_use_registers_one_and_five_for_the_second_and_last_pairs()
    {
        // Arrange
        var console = Start(197, 8, 64, 2);

        // Act
        console.Write(0x8000, 0);
        console.Write(0x8001, 6);
        console.Write(0x8000, 1);
        console.Write(0x8001, 8);
        console.Write(0x8000, 2);
        console.Write(0x8001, 12);
        console.Write(0x8000, 5);
        console.Write(0x8001, 19);

        // Assert
        Assert.That(Video(console, 0x0000), Is.EqualTo(12));
        Assert.That(Video(console, 0x0800), Is.EqualTo(18));
        Assert.That(Video(console, 0x1000), Is.EqualTo(24));
        Assert.That(Video(console, 0x1800), Is.EqualTo(38));
    }

    [Test]
    public void mapper_208_should_apply_protection_on_writes_and_select_thirty_two_kib_by_data()
    {
        // Arrange
        var console = Start(208, 8, 32);

        // Act
        console.Write(0x4800, 0x30);
        console.Write(0x5000, 0x9B);
        console.Write(0x5802, 0x63);
        console.Write(0x5000, 0);
        console.Write(0x5803, 0x23);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(console.Read(0x5802), Is.EqualTo(0x63));
        Assert.That(console.Read(0x5803), Is.EqualTo(0x7A));
    }

    [Test]
    public void mapper_208_submapper_one_should_align_register_six_to_thirty_two_kib()
    {
        // Arrange
        var console = Start(208, 8, 32, 1);

        // Act
        console.Write(0x8000, 6);
        console.Write(0x8001, 5);
        console.Write(0x4800, 17);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
    }

    [Test]
    public void mapper_217_should_translate_the_scrambled_command_and_gate_data_writes()
    {
        // Arrange
        var console = Start(217, 16, 32);

        // Act
        console.Write(0x5001, 8);
        console.Write(0x8001, 1);
        console.Write(0xA000, 7);
        console.Write(0xA000, 4);
        var selected = Banks(console);
        console.Write(0x5000, 0x84);

        // Assert
        Assert.That(selected, Is.EqualTo(new[] { 7, 1, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 8, 9 }));
    }

    [Test]
    public void mapper_219_should_reverse_program_data_and_assemble_character_bits()
    {
        // Arrange
        var console = Start(219, 8, 16);

        // Act
        console.Write(0x8002, 37);
        console.Write(0x8001, 36);
        console.Write(0x8000, 8);
        console.Write(0x8001, 3);
        console.Write(0x8000, 9);
        console.Write(0x8001, 13);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 9, 14, 15 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(54));
    }

    [Test]
    public void mapper_248_should_support_the_legacy_mapper_115_number()
    {
        // Arrange
        var console = Start(248, 16, 32);

        // Act
        console.Write(0x6000, 0x86);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
    }

    [Test]
    public void mapper_251_should_use_the_four_register_mapper_45_sequence()
    {
        // Arrange
        var console = Start(251, 32, 64);

        // Act
        console.Write(0x6000, 32);
        console.Write(0x6000, 16);
        console.Write(0x6000, 14);
        console.Write(0x6000, 48);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 16, 17, 30, 31 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(32));
    }

    [Test]
    public void coolboy_should_restrict_outer_masks_and_enable_linear_banks()
    {
        // Arrange
        var console = Start(268, 64, 0);

        // Act
        console.Write(0x6000, 0x41);
        console.Write(0x6001, 0x82);
        console.Write(0x6003, 0x14);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 20, 21, 22, 23 }));
    }

    [Test]
    public void mindkids_should_use_the_five_thousand_register_window()
    {
        // Arrange
        var console = Start(268, 64, 0, 1);

        // Act
        console.Write(0x5000, 0x41);
        console.Write(0x5001, 0x82);
        console.Write(0x5003, 0x14);
        console.Write(0x6003, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 20, 21, 22, 23 }));
    }

    [Test]
    public void mapper_291_should_allow_selecting_a_group_even_when_ram_is_disabled()
    {
        // Arrange
        var console = Start(291, 16, 64);

        // Act
        console.Write(0xA001, 0);
        console.Write(0x6000, 0x64);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 24, 25, 26, 27 }));
    }

    [Test]
    public void realtec_432_should_separate_outer_program_and_character_bits()
    {
        // Arrange
        var console = Start(432, 32, 64);

        // Act
        console.Write(0x6001, 0x17);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 48, 49, 62, 63 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(128));
    }

    [Test]
    public void sachen_512_should_preserve_ciram_when_switching_to_external_nametables()
    {
        // Arrange
        var console = Start(512, 16, 16);

        // Act
        Store(console, 0x2000, 0x45);
        console.Write(0x4100, 1);
        var external = Pages(console);
        console.Write(0x4100, 2);
        Store(console, 0, 0xA1);
        var character = Video(console, 0);
        console.Write(0x4100, 0);

        // Assert
        Assert.That(external, Is.EqualTo(new[] { 1, 2, 3, 4 }));
        Assert.That(character, Is.EqualTo(0xA1));
        Assert.That(Video(console, 0x2000), Is.EqualTo(0x45));
        Assert.That(Video(console, 0x0000), Is.Zero);
    }
}
