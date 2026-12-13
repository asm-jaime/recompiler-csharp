using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SeiTests
{
    [Test]
    public void generated_sei_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x78);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 1);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_sei_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x78);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void harness_should_fail_when_one_dummy_read_is_removed()
    {
        // Arrange
        var suite = new InstructionVectors(0x78);
        using var vectors = suite.ReadVectors();
        var test = vectors.RootElement[0];
        var incomplete = suite.ExpectedTrace(test)[..1];

        // Act
        var difference = suite.FirstDifference(test.GetProperty("name").GetString()!, incomplete, suite.ExpectedTrace(test));

        // Assert
        Assert.That(difference, Does.Contain("78 ac 1b").And.Contains("cycle 2"));
    }

    [Test]
    public void sei_should_read_the_next_opcode_twice_across_the_instruction_boundary()
    {
        // Arrange
        var cartridge = SeiCartridge();
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        program.Step(machine);
        var afterSei = machine.State;
        program.Step(machine);

        // Assert
        Assert.That(compilation.Instructions[0].OperandOffset, Is.Null);
        Assert.That(afterSei.ProgramCounter, Is.EqualTo(0x8001));
        Assert.That(afterSei.Status, Is.EqualTo(0x24));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8000));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0x8000, 0x78),
            new BusAccess(2, BusAccessKind.Read, 0x8001, 0x4C),
            new BusAccess(3, BusAccessKind.Read, 0x8001, 0x4C),
            new BusAccess(4, BusAccessKind.Read, 0x8002, 0x00),
            new BusAccess(5, BusAccessKind.Read, 0x8003, 0x80)
        }));
    }

    private NromCartridge SeiCartridge()
    {
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] bytes = [0x78, 0x4C, 0x00, 0x80];
        bytes.CopyTo(image.Bytes, image.ProgramStart);
        return NromCartridge.FromINes(image.Bytes);
    }
}
