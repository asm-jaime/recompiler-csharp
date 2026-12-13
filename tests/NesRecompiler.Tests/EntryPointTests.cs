using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class EntryPointTests
{
    [Test]
    public void game_discovery_should_include_nmi_irq_and_extra_indirect_targets_only_once()
    {
        // Arrange
        var image = new NromImage();
        byte[] reset = [0x6C, 0x10, 0x80];
        reset.CopyTo(image.Bytes, image.ProgramStart);
        image.Bytes[image.ProgramStart + 0x10] = 0x20;
        image.Bytes[image.ProgramStart + 0x11] = 0x80;
        byte[] indirect = [0xA9, 0x55, 0x4C, 0, 0x80];
        indirect.CopyTo(image.Bytes, image.ProgramStart + 0x20);
        image.Bytes[image.ProgramStart + 0x100] = 0x40;
        image.Bytes[image.ProgramStart + 0x200] = 0x40;
        byte[] vectors = [0, 0x81, 0, 0x80, 0, 0x82];
        vectors.CopyTo(image.Bytes, image.ProgramStart + 0x3FFA);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var compilation = new NesPipeline().CompileGame(cartridge, [0x8020, 0x8100]);
        var program = new SourceCompiler().Compile(compilation.Source);
        program.Step(machine);
        program.Step(machine);

        // Assert
        Assert.That(compilation.Instructions.Select(i => i.Address),
            Is.EquivalentTo(new[] { 0x8000, 0x8020, 0x8022, 0x8100, 0x8200 }));
        Assert.That(machine.Accumulator, Is.EqualTo(0x55));
    }

    [Test]
    public void page_dispatch_should_keep_the_live_pc_when_a_branch_crosses_pages()
    {
        // Arrange
        var bytes = new byte[0x110];
        Array.Fill(bytes, (byte)0xEA);
        bytes[0xFE] = 0x10;
        bytes[0xFF] = 3;
        new byte[] { 0x4C, 0, 0x80, 0xA2, 0x13, 0x4C, 0, 0x80 }.CopyTo(bytes, 0x100);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);

        // Act
        for (var step = 0; step < 256; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(machine.State.X, Is.EqualTo(0x13));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8105));
    }

    [Test]
    public void nrom_dispatch_should_switch_on_pc_and_check_all_origins_inside_the_case()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge([0x4C, 0x00, 0x80]);

        // Act
        var source = new NesPipeline().CompileGame(cartridge).Source;

        // Assert
        Assert.That(source, Does.Contain("switch (machine.ProgramCounter)"));
        Assert.That(source, Does.Contain("case 0x8000: machine.RequireMapping(0x0000, 0x0001, 0x0002);"));
    }
}
