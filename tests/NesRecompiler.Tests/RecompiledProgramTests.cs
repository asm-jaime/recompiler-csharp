using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RecompiledProgramTests
{
    [Test]
    public void recompiled_program_should_store_the_accumulator_in_zero_page()
    {
        // Arrange
        var image = new NromImage();
        byte[] program = [0xA9, 0x2A, 0x85, 0x02, 0x4C, 0x04, 0x80];
        program.CopyTo(image.Bytes, image.ProgramStart);
        image.Bytes[0x400D] = 0x80;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var accesses = new List<string>();
        const int resetCycles = 7;
        var machine = new RecompiledMachine(cartridge);
        machine.BusAccessed += access =>
            accesses.Add($"{resetCycles + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var dendyTrace = File.ReadAllLines(Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-nrom.txt"));

        // Act
        var compilation = new NesPipeline().Compile(cartridge);
        var generated = CompileSource(compilation.Source);
        generated.Step(machine);
        generated.Step(machine);
        generated.Step(machine);

        // Assert
        Assert.That(machine.Accumulator, Is.EqualTo(0x2A));
        Assert.That(machine.PeekZeroPage(0x02), Is.EqualTo(0x2A));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8004));
        Assert.That(machine.Cycles, Is.EqualTo(8));
        Assert.That(accesses, Is.EqualTo(dendyTrace), "NesHawk 2.11 Dendy, cycles 8-15");
        Assert.That(compilation.Instructions.Select(instruction => instruction.ProgramOffset), Is.EqualTo(new[] { 0, 2, 4 }));
    }

    [Test]
    public void generated_code_should_follow_jumps_and_update_negative_and_zero_flags()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[0x800C] = 0x10;
        image.Bytes[0x800D] = 0xC0;
        byte[] entry = [0x4C, 0x23, 0x81];
        byte[] loop = [0xA9, 0x80, 0x85, 0xFF, 0xA9, 0x00, 0x4C, 0x23, 0x81];
        entry.CopyTo(image.Bytes, image.ProgramStart + 0x4010);
        loop.CopyTo(image.Bytes, image.ProgramStart + 0x123);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var generated = CompileSource(new NesPipeline().Compile(cartridge).Source);
        generated.Step(machine);
        generated.Step(machine);
        generated.Step(machine);
        var afterStore = (machine.Negative, machine.Zero);
        generated.Step(machine);
        generated.Step(machine);

        // Assert
        Assert.That(afterStore, Is.EqualTo((true, false)));
        Assert.That((machine.Negative, machine.Zero), Is.EqualTo((false, true)));
        Assert.That(machine.Accumulator, Is.Zero);
        Assert.That(machine.PeekZeroPage(0xFF), Is.EqualTo(0x80));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8123));
        Assert.That(machine.Cycles, Is.EqualTo(13));
    }

    [Test]
    public void discovery_should_keep_mirrored_instruction_addresses_distinct()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] jump = [0x4C, 0x00, 0xC0];
        jump.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        var instructions = new NesPipeline().Compile(cartridge).Instructions;

        // Assert
        Assert.That(instructions.Select(instruction => instruction.Address), Is.EqualTo(new[] { 0x8000, 0xC000 }));
        Assert.That(instructions.Select(instruction => instruction.ProgramOffset), Is.EqualTo(new[] { 0, 0 }));
    }

    [Test]
    public void discovery_should_refuse_an_unknown_opcode_at_its_cpu_address()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0xC0;
        image.Bytes[image.ProgramStart] = 0xEA;
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        Action generate = () => new NesPipeline().Compile(cartridge);

        // Assert
        Assert.That(generate, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$EA").And.Message.Contains("$C000"));
    }

    [Test]
    public void discovery_should_refuse_a_jump_into_writable_ram()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] jump = [0x4C, 0x34, 0x02];
        jump.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        Action generate = () => new NesPipeline().Compile(cartridge);

        // Assert
        Assert.That(generate, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$0234"));
    }

    private IRecompiledProgram CompileSource(string source)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(RecompiledMachine).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("NromProgram", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("RecompiledProgram", throwOnError: true)!;
        return (IRecompiledProgram)Activator.CreateInstance(type)!;
    }
}
