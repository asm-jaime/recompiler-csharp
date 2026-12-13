using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class AudioTests
{
    [Test]
    public void channel_status_should_require_a_length_load_and_clear_on_disable()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x4015, 0x0F);

        // Act
        var enabled = console.Read(0x4015);
        console.Write(0x4003, 0);
        console.Write(0x400B, 0);
        var loaded = console.Read(0x4015);
        console.Write(0x4015, 0);
        var disabled = console.Read(0x4015);

        // Assert
        Assert.That(enabled & 15, Is.Zero);
        Assert.That(loaded & 15, Is.EqualTo(5));
        Assert.That(disabled & 15, Is.Zero);
    }

    [Test]
    public void pulse_should_produce_a_dendy_clocked_square_wave_and_stop_on_disable()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        console.Write(0x4015, 1);
        console.Write(0x4000, 0xBF);
        console.Write(0x4001, 8);
        console.Write(0x4002, 251);
        console.Write(0x4003, 0);

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        var sound = console.Samples.ToArray();
        console.Write(0x4015, 0);
        console.RunFrame(program);
        console.RunFrame(program);
        var muted = console.Samples.ToArray();

        // Assert
        Assert.That(sound.Length, Is.InRange(959, 961));
        Assert.That(sound.Max() - sound.Min(), Is.GreaterThan(1000));
        Assert.That(sound.Zip(sound.Skip(1)).Count(pair => pair.First <= 0 && pair.Second > 0), Is.InRange(8, 9));
        Assert.That(muted.Max() - muted.Min(), Is.LessThan(50));
    }

    [Test]
    public void frame_interrupt_should_clear_on_status_read_and_stay_off_when_inhibited()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        console.Write(0x4017, 0);

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        var first = console.Read(0x4015);
        var second = console.Read(0x4015);
        console.Write(0x4017, 0x40);
        console.RunFrame(program);

        // Assert
        Assert.That(first & 0x40, Is.EqualTo(0x40));
        Assert.That(second & 0x40, Is.Zero);
        Assert.That(console.IrqAsserted, Is.False);
    }
}
