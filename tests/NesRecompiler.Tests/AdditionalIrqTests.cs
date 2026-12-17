using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class AdditionalIrqTests : BoardFixture
{
    [Test]
    public void mapper_42_should_hold_irq_during_the_final_quarter_and_bank_the_lower_window()
    {
        // Arrange
        var console = Start(42, 8, 16);

        // Act
        console.Write(0x8000, 9);
        console.Write(0xE000, 3);
        console.Write(0xE001, 8);
        console.Write(0xE002, 2);
        Run(console, 24575);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xE002, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(console.Read(0x6000), Is.EqualTo(3));
        Assert.That(Video(console, 0x0000), Is.EqualTo(72));
        Assert.That(Pages(console), Is.EqualTo(new[] { 2, 2, 4, 4 }));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mapper_43_should_swap_lower_and_vector_pages_and_fire_after_4096_clocks()
    {
        // Arrange
        var console = Start(43, 5, 0);

        // Act
        console.Write(0x4022, 4);
        var before = Banks(console);
        var low = console.Read(0x6000);
        console.Write(0x4120, 1);
        console.Write(0x4122, 1);
        Run(console, 4095);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0x8122, 0);

        // Assert
        Assert.That(before, Is.EqualTo(new[] { 1, 0, 6, 9 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 1, 0, 6, 8 }));
        Assert.That(low, Is.EqualTo(2));
        Assert.That(console.Read(0x6000), Is.Zero);
        Assert.That(console.Read(0x5000), Is.EqualTo(8));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void sunsoft_3_should_write_high_then_low_and_fire_on_counter_underflow()
    {
        // Arrange
        var console = Start(67, 8, 16);

        // Act
        console.Write(0xF800, 5);
        console.Write(0x9800, 12);
        console.Write(0xE800, 2);
        console.Write(0xC800, 1);
        console.Write(0xC800, 2);
        console.Write(0xD800, 16);
        Run(console, 258);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xD800, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 10, 11, 14, 15 }));
        Assert.That(Video(console, 0x0800), Is.EqualTo(24));
        Assert.That(Pages(console), Is.EqualTo(new[] { 4, 4, 4, 4 }));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mapper_91_should_decode_low_registers_and_fire_after_eight_qualified_edges()
    {
        // Arrange
        var console = Start(91, 8, 32);

        // Act
        console.Write(0x6003, 19);
        console.Write(0x7001, 5);
        console.Write(0x7000, 9);
        console.Write(0x7003, 0);
        Edges(console, 7);
        var early = console.IrqAsserted;
        Edges(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0x7002, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 9, 5, 14, 15 }));
        Assert.That(Video(console, 0x1800), Is.EqualTo(38));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void mapper_105_should_unlock_upper_program_banks_after_the_timer_enable_sequence()
    {
        // Arrange
        var console = Start(105, 16, 0);

        // Act
        Serial(console, 0xE000, 3);
        var locked = Banks(console);
        Serial(console, 0xA000, 2);
        Serial(console, 0xA000, 22);
        var lower = Banks(console);
        Serial(console, 0xA000, 24);

        // Assert
        Assert.That(locked, Is.EqualTo(new[] { 0, 1, 2, 3 }));
        Assert.That(lower, Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(Banks(console), Is.EqualTo(new[] { 22, 23, 30, 31 }));
        Assert.That(Video(console, 0x0000), Is.Zero);
    }

    [Test]
    public void mapper_117_should_arm_once_per_reload_until_acknowledged()
    {
        // Arrange
        var console = Start(117, 8, 16);

        // Act
        console.Write(0x8001, 6);
        console.Write(0xA002, 42);
        console.Write(0xD000, 0);
        console.Write(0xC001, 2);
        console.Write(0xC003, 0);
        console.Write(0xE000, 1);
        Edges(console, 1);
        var early = console.IrqAsserted;
        Edges(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xC002, 0);
        Edges(console, 2);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 12, 6, 14, 15 }));
        Assert.That(Video(console, 0x0800), Is.EqualTo(42));
        Assert.That(Pages(console), Is.EqualTo(new[] { 3, 4, 3, 4 }));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void kaiser_202_should_select_lower_rom_and_combine_four_irq_nibbles()
    {
        // Arrange
        var console = Start(142, 8, 0);

        // Act
        console.Write(0xE000, 2);
        console.Write(0xF000, 5);
        console.Write(0xE000, 4);
        console.Write(0xF000, 7);
        console.Write(0xE000, 5);
        console.Write(0xF000, 4);
        console.Write(0x8000, 11);
        console.Write(0x9000, 15);
        console.Write(0xA000, 15);
        console.Write(0xB000, 15);
        console.Write(0xC000, 2);
        Run(console, 3);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xD000, 0);

        // Assert
        Assert.That(Bank(console, 0xA000), Is.EqualTo(5));
        Assert.That(console.Read(0x6000), Is.EqualTo(7));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void waixing_253_should_route_selected_pages_to_ram_and_count_each_114_clocks()
    {
        // Arrange
        var console = Start(253, 9, 16);

        // Act
        console.Write(0x8010, 7);
        console.Write(0xA010, 2);
        console.Write(0xB000, 4);
        Store(console, 0, 0x57);
        console.Write(0xB000, 8);
        console.Write(0xB004, 8);
        console.Write(0xB004, 0);
        console.Write(0xB000, 4);
        var readOnly = Video(console, 0);
        console.Write(0xB000, 8);
        console.Write(0xB004, 12);
        console.Write(0xB004, 0);
        console.Write(0xB000, 4);
        console.Write(0xF000, 14);
        console.Write(0xF004, 15);
        console.Write(0xF008, 2);
        Run(console, 227);
        var early = console.IrqAsserted;
        Run(console, 1);
        var fired = console.IrqAsserted;
        console.Write(0xF008, 0);

        // Assert
        Assert.That(Banks(console), Is.EqualTo(new[] { 7, 2, 16, 17 }));
        Assert.That(readOnly, Is.EqualTo(4));
        Assert.That(Video(console, 0x0000), Is.EqualTo(0x57));
        Assert.That(early, Is.False);
        Assert.That(fired, Is.True);
        Assert.That(console.IrqAsserted, Is.False);
    }

    private void Edges(DendyConsole console, int count)
    {
        for (var index = 0; index < count; index++)
        {
            Video(console, 0);
            Run(console, 4);
            Video(console, 0x1000);
        }
    }

    private void Serial(DendyConsole console, ushort address, byte value)
    {
        for (var bit = 0; bit < 5; bit++)
        {
            console.Write(address, (byte)((value >> bit) & 1));
            console.Read(0);
        }
    }
}
