using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class AdditionalMmc3Tests : BoardFixture
{
    [Test]
    public void mapper_12_should_select_upper_character_bits_by_physical_half()
    {
        // Arrange
        var image = Image(12, 16, 64);
        image[16 + 262144 + 256 * 1024] = 0x84;
        image[16 + 262144 + 260 * 1024] = 0x36;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        console.Write(0x4100, 1);
        var selected = Video(console, 0);
        var ordinary = Video(console, 0x1000);
        console.Write(0x5100, 16);

        // Assert
        Assert.That(selected, Is.EqualTo(0x84));
        Assert.That(ordinary, Is.EqualTo(4));
        Assert.That(Video(console, 0x0000), Is.Zero);
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x36));
    }

    [Test]
    public void mapper_114_should_accept_one_data_write_and_override_the_program_in_both_halves()
    {
        // Arrange
        var console = Start(114, 16, 32);

        // Act
        console.Write(0xA000, 4);
        console.Write(0xC000, 7);
        console.Write(0xC000, 9);
        var normal = Banks(console);
        console.Write(0x6000, 0x85);

        // Assert
        Assert.That(normal, Is.EqualTo(new[] { 7, 1, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 10, 11 }));
    }

    [Test]
    public void mapper_119_should_keep_its_selected_character_ram_distinct_from_rom()
    {
        // Arrange
        var console = Start(119, 8, 8);

        // Act
        console.Write(0x8000, 2);
        console.Write(0x8001, 64);
        Store(console, 0x1000, 0x57);
        console.Write(0x8000, 2);
        console.Write(0x8001, 18);
        Store(console, 0x1000, 0x23);
        var rom = Video(console, 0x1000);
        console.Write(0x8000, 2);
        console.Write(0x8001, 72);

        // Assert
        Assert.That(rom, Is.EqualTo(18));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x57));
    }

    [Test]
    public void mapper_191_should_keep_its_selected_character_ram_distinct_from_rom()
    {
        // Arrange
        var console = Start(191, 8, 8);

        // Act
        console.Write(0x8000, 2);
        console.Write(0x8001, 128);
        Store(console, 0x1000, 0x57);
        console.Write(0x8000, 2);
        console.Write(0x8001, 18);
        Store(console, 0x1000, 0x23);
        var rom = Video(console, 0x1000);
        console.Write(0x8000, 2);
        console.Write(0x8001, 130);

        // Assert
        Assert.That(rom, Is.EqualTo(18));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x57));
    }

    [Test]
    public void mapper_192_should_keep_its_selected_character_ram_distinct_from_rom()
    {
        // Arrange
        var console = Start(192, 8, 8);

        // Act
        console.Write(0x8000, 2);
        console.Write(0x8001, 8);
        Store(console, 0x1000, 0x57);
        console.Write(0x8000, 2);
        console.Write(0x8001, 18);
        Store(console, 0x1000, 0x23);
        var rom = Video(console, 0x1000);
        console.Write(0x8000, 2);
        console.Write(0x8001, 8);

        // Assert
        Assert.That(rom, Is.EqualTo(18));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x57));
    }

    [Test]
    public void mapper_195_should_keep_its_selected_character_ram_distinct_from_rom()
    {
        // Arrange
        var console = Start(195, 8, 8);

        // Act
        console.Write(0x8000, 2);
        console.Write(0x8001, 0);
        Store(console, 0x1000, 0x57);
        console.Write(0x8000, 2);
        console.Write(0x8001, 18);
        Store(console, 0x1000, 0x23);
        var rom = Video(console, 0x1000);
        console.Write(0x8000, 2);
        console.Write(0x8001, 0);

        // Assert
        Assert.That(rom, Is.EqualTo(18));
        Assert.That(Video(console, 0x1000), Is.EqualTo(0x57));
    }

    [Test]
    public void mapper_123_should_permute_select_bits_and_support_repeated_or_paired_program()
    {
        // Arrange
        var console = Start(123, 16, 32);

        // Act
        console.Write(0x8000, 5);
        console.Write(0x8001, 8);
        var normal = Banks(console);
        console.Write(0x5800, 0x49);
        var mirror = Banks(console);
        console.Write(0x5800, 0x4B);

        // Assert
        Assert.That(normal, Is.EqualTo(new[] { 0, 8, 30, 31 }));
        Assert.That(mirror, Is.EqualTo(new[] { 6, 7, 6, 7 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 6, 7 }));
    }

    [Test]
    public void mapper_134_should_latch_outer_program_and_character_only_at_6001()
    {
        // Arrange
        var image = Image(134, 32, 64);
        image[16 + 524288 + 256 * 1024] = 0x3F;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));

        // Act
        console.Write(0x6000, 0x22);
        var before = Banks(console);
        console.Write(0x6001, 0x22);

        // Assert
        Assert.That(before, Is.EqualTo(new[] { 0, 1, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 32, 33, 62, 63 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x3F));
    }

    [Test]
    public void mapper_182_should_decode_remote_bank_ports_and_mirror_writes()
    {
        // Arrange
        var console = Start(182, 16, 32);

        // Act
        console.Write(0x8001, 1);
        console.Write(0xA000, 4);
        console.Write(0xC000, 7);
        console.Write(0xC000, 9);
        console.Write(0xA000, 7);
        console.Write(0xC000, 14);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 9, 1, 30, 31 }));
        Assert.That(Video(console, 0x1800), Is.EqualTo(14));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_189_should_join_nibbles_and_ignore_normal_program_banks()
    {
        // Arrange
        var console = Start(189, 16, 16);

        // Act
        console.Write(0x4120, 0x41);
        console.Write(0x8000, 6);
        console.Write(0x8001, 3);
        console.Write(0x8000, 2);
        console.Write(0x8001, 18);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 20, 21, 22, 23 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(18));
    }

    [Test]
    public void mapper_197_should_pair_upper_pages_and_switch_the_lower_four_together()
    {
        // Arrange
        var console = Start(197, 8, 64);

        // Act
        console.Write(0x8000, 0);
        console.Write(0x8001, 6);
        console.Write(0x8000, 2);
        console.Write(0x8001, 9);
        console.Write(0x8000, 3);
        console.Write(0x8001, 12);

        // Assert
        Assert.That(Video(console, 0x0000), Is.EqualTo(12));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(15));
        Assert.That(Video(console, 0x1000), Is.EqualTo(18));
        Assert.That(Video(console, 0x1800), Is.EqualTo(24));
    }

    [Test]
    public void mapper_198_should_mask_large_program_indices_and_mirror_four_kib_of_ram()
    {
        // Arrange
        var console = Start(198, 64, 0);

        // Act
        console.Write(0x8000, 70);
        console.Write(0x8001, 0x76);
        console.Write(0x5201, 0x72);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 70, 1, 126, 127 }));
        Assert.That(console.Read(0x6201), Is.EqualTo(0x72));
        Assert.That(console.Read(0x7201), Is.EqualTo(0x72));
    }

    [Test]
    public void mapper_199_should_control_both_fixed_slots_and_individual_lower_character_pages()
    {
        // Arrange
        var console = Start(199, 32, 16);

        // Act
        console.Write(0x8000, 8);
        console.Write(0x8001, 13);
        console.Write(0x8000, 9);
        console.Write(0x8001, 9);
        console.Write(0x8000, 10);
        console.Write(0x8001, 22);
        console.Write(0x8000, 11);
        console.Write(0x8001, 7);
        Store(console, 0x0C00, 0x32);
        console.Write(0xA000, 2);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 13, 9 }));
        Assert.That(Video(console, 0x0400), Is.EqualTo(22));
        Assert.That(Video(console, 0x0C00), Is.EqualTo(0x32));
        Assert.That(Pages(console), Is.EqualTo(new[] { 4, 4, 4, 4 }));
    }

    [Test]
    public void mapper_245_should_use_the_second_character_line_for_outer_program_selection()
    {
        // Arrange
        var console = Start(245, 64, 0);

        // Act
        console.Write(0x8000, 6);
        console.Write(0x8001, 5);
        var lower = Banks(console);
        Store(console, 0x0400, 0x37);
        console.Write(0x8000, 0);
        console.Write(0x8001, 2);
        console.Write(0x8000, 128);

        // Assert
        Assert.That(lower, Is.EqualTo(new[] { 5, 1, 62, 63 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 69, 65, 126, 127 }));
        Assert.That(Video(console, 0x1400), Is.EqualTo(0x37));
    }

    [Test]
    public void mapper_249_should_permute_program_and_character_pages_after_unlock()
    {
        // Arrange
        var console = Start(249, 16, 32);

        // Act
        console.Write(0x8000, 6);
        console.Write(0x8001, 18);
        console.Write(0x8000, 2);
        console.Write(0x8001, 20);
        var normal = Banks(console);
        console.Write(0x5000, 2);

        // Assert
        Assert.That(normal, Is.EqualTo(new[] { 18, 1, 30, 31 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 1, 30, 31 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(96));
    }

    [Test]
    public void mapper_250_should_take_command_and_data_from_the_address()
    {
        // Arrange
        var console = Start(250, 8, 16);

        // Act
        console.Write(0x8006, 23);
        console.Write(0x8405, 12);
        console.Write(0x8002, 15);
        console.Write(0x8424, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 1, 14, 15 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(36));
    }

    [Test]
    public void kof97_should_swap_register_addresses_and_data_pins()
    {
        // Arrange
        var console = Start(263, 16, 16);

        // Act
        console.Write(0x8000, 0x21);
        console.Write(0x9000, 3);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 1, 30, 31 }));
    }
}
