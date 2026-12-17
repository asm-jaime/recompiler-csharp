using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class ExpansionCodeTests : BoardFixture
{
    [Test]
    public void mapper_208_should_jump_through_the_protection_registers_in_a_full_program()
    {
        // Arrange
        var image = Image(208, 8, 32);
        image[16 + 131072 - 4] = 0;
        image[16 + 131072 - 3] = 0x58;
        var cartridge = NromCartridge.FromINes(image);
        var console = DendyConsole.PowerOn(cartridge);
        var program = new SourceCompiler().Compile(new NesPipeline().CompileFullGame(cartridge));
        console.Write(0x5000, 0x48);
        console.Write(0x5800, 0x4C);
        console.Write(0x5801, 0x12);
        console.Write(0x5802, 0x83);

        // Act
        program.Step(console.Cpu);

        // Assert
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8312));
    }

    [Test]
    public void mapper_198_should_fetch_code_in_the_low_work_ram_mirror()
    {
        // Arrange
        var image = Image(198, 64, 0);
        image[16 + 1048576 - 4] = 0x02;
        image[16 + 1048576 - 3] = 0x50;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        console.Write(0x6002, 0x4C);

        // Act
        var opcode = console.Cpu.CodeByte(0);

        // Assert
        Assert.That(opcode, Is.EqualTo(0x4C));
    }
}
