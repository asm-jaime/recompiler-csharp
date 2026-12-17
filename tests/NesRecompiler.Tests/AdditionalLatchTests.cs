namespace NesRecompiler.Tests;

public sealed class AdditionalLatchTests : BoardFixture
{
    [Test]
    public void mapper_213_should_split_address_lines_between_program_and_character()
    {
        // Arrange
        var console = Start(213, 8, 8);

        // Act
        console.Write(0x802C, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(40));
    }

    [Test]
    public void mapper_214_should_repeat_selected_sixteen_kib_page()
    {
        // Arrange
        var console = Start(214, 4, 4);

        // Act
        console.Write(0x800B, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 4, 5, 4, 5 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(24));
    }

    [Test]
    public void kaiser_7057_should_assemble_two_kib_banks_from_nibbles()
    {
        // Arrange
        var console = Start(220, 8, 0);

        // Act
        console.Write(0xB000, 4);
        console.Write(0xB001, 1);
        console.Write(0xD002, 8);
        console.Write(0xD003, 1);
        console.Write(0x9000, 1);

        // Assert
        Assert.That(console.ProgramOffset(0x8000), Is.EqualTo(40960));
        Assert.That(console.ProgramOffset(0x6800), Is.EqualTo(49152));
        Assert.That(console.Read(0x6800), Is.EqualTo(6));
        Assert.That(console.ProgramOffset(0xA000), Is.EqualTo(0x1A000));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void mapper_229_should_select_the_menu_or_a_repeated_game_page()
    {
        // Arrange
        var console = Start(229, 32, 32);

        // Act
        console.Write(0x8025, 0);
        var banksAtSelection = Banks(console);
        var characters = Video(console, 0);
        console.Write(0x8000, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(banksAtSelection, Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(characters, Is.EqualTo(40));
    }

    [Test]
    public void mapper_230_should_start_with_eight_switchable_pages_and_the_last_fixed()
    {
        // Arrange
        var console = Start(230, 40, 0);

        // Act
        console.Write(0x8000, 13);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void mapper_233_should_reserve_the_upper_group_bit_for_reset()
    {
        // Arrange
        var console = Start(233, 64, 0);

        // Act
        console.Write(0x8000, 0xE5);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 10, 11 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
    }

    [Test]
    public void waixing_242_should_bank_by_address_and_change_mirroring()
    {
        // Arrange
        var console = Start(242, 32, 0);

        // Act
        console.Write(0x80BB, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 28, 29, 30, 31 }));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
    }

    [Test]
    public void mapper_244_should_apply_distinct_permutations_for_program_and_character()
    {
        // Arrange
        var console = Start(244, 8, 8);

        // Act
        console.Write(0x8000, 0x21);
        console.Write(0x8000, 0x4B);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        Assert.That(Video(console, 0x0000), Is.EqualTo(48));
    }

    [Test]
    public void mapper_246_should_bank_only_on_register_writes_below_6800()
    {
        // Arrange
        var console = Start(246, 32, 64);

        // Act
        console.Write(0x6000, 5);
        console.Write(0x6003, 7);
        console.Write(0x6006, 21);
        console.Write(0x6800, 0x63);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 5, 1, 62, 7 }));
        Assert.That(Video(console, 0x1000), Is.EqualTo(42));
        Assert.That(console.Read(0x6800), Is.EqualTo(0x63));
    }
}
