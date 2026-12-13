using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ProgramDataTests
{
    [Test]
    public void immediate_edit_should_change_the_result_after_checking_the_original_fetch()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0xA9, 1, 0xA2, 2, 0xA0, 3]);
        var cpu = new RecompiledMachine(cartridge);
        var bus = new List<BusAccess>();
        cpu.BusAccessed += bus.Add;

        // Act
        cpu.LoadAccumulatorImmediate(1, replacement: 0x80);
        cpu.LoadXImmediate(2, replacement: 0x42);
        cpu.LoadY(cpu.Immediate(0xA0, 3, replacement: 0));

        // Assert
        Assert.That(cpu.Accumulator, Is.EqualTo(0x80));
        Assert.That(cpu.State.X, Is.EqualTo(0x42));
        Assert.That(cpu.State.Y, Is.Zero);
        Assert.That(cpu.Zero, Is.True);
        Assert.That(bus.Select(access => access.Value), Is.EqualTo(new byte[] { 0xA9, 1, 0xA2, 2, 0xA0, 3 }));
    }

    [Test]
    public void edited_table_read_should_keep_instruction_fetches_and_the_original_image_intact()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0xAD, 0, 0x80, 0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var bus = new List<BusAccess>();
        console.Cpu.BusAccessed += bus.Add;

        // Act
        console.DefineTable(0, [0x42]);
        program.Step(console.Cpu);

        // Assert
        Assert.That(console.Cpu.Accumulator, Is.EqualTo(0x42));
        Assert.That(bus.Select(access => access.Value), Is.EqualTo(new byte[] { 0xAD, 0, 0x80, 0x42 }));
        Assert.That(cartridge.ProgramRom.Span[0], Is.EqualTo(0xAD));
    }
}
