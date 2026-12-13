using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class Mmc3Tests
{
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
}
