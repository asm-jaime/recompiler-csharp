using System.Buffers.Binary;
using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ps1Recompiler.Discovery;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Tests;

public sealed class StructureTests
{
    private const uint Start = 0x80010000;
    private const uint Data = 0x80020000;

    private sealed class Clock : IDevices
    {
        public long NextEvent { get; set; } = long.MaxValue;

        public uint Read(uint address, int size)
        {
            return 0;
        }

        public void Write(uint address, uint value, int size)
        {
        }
    }

    private byte[] Executable(uint[] words)
    {
        var file = new byte[0x800 + words.Length * 4];
        "PS-X EXE"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), Start);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24), Start);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(28), words.Length * 4);
        for (var index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x800 + index * 4), words[index]);
        }

        return file;
    }

    private WrittenProgram Generate(uint[] words)
    {
        return new ProgramWriter().Write(new Ps1Pipeline().Compile(Executable(words)));
    }

    private string Functions(WrittenProgram program)
    {
        return string.Concat(program.Functions.Select(function => program.Files[function.File]));
    }

    private Assembly Load(IReadOnlyDictionary<string, string> files)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var trees = files.Where(file => file.Key.EndsWith(".cs")).Select(file => CSharpSyntaxTree.ParseText("using System;\n" + file.Value));
        var compilation = CSharpCompilation.Create(Guid.NewGuid().ToString("N"), trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        result.Diagnostics.Where(entry => entry.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        return Assembly.Load(output.ToArray());
    }

    private (Cpu Cpu, CodeCache Code, byte[] Memory) Machine(uint[] words, IDevices devices)
    {
        var memory = new byte[Cpu.RamSize];
        for (var index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x10000 + index * 4), words[index]);
        }

        var code = new CodeCache(memory, new byte[0x80000]);
        return (new Cpu(memory, devices, code) { ProgramCounter = Start, Ra = 0x80000000, Sp = 0x80100000 }, code, memory);
    }

    private int Run(Cpu cpu, CodeCache code, int limit)
    {
        var generated = 0;
        for (var step = 0; step < limit && cpu.ProgramCounter != 0x80000000; step++)
        {
            code.Overwritten = false;
            var block = code.Find(cpu.ProgramCounter);
            generated += Convert.ToInt32(block.FromDisc);
            cpu.ProgramCounter = block.Run(cpu);
            cpu.Cycles += block.Cost;
        }

        return generated;
    }

    private uint Branch(int operation, int source, int target, int offset)
    {
        return (uint)operation << 26 | (uint)source << 21 | (uint)target << 16 | (ushort)offset;
    }

    private uint[] RandomProgram(Random random)
    {
        const int count = 40;
        var words = new List<uint> { 0x3C1D8002, 0x24080028 };
        for (var index = 0; index < count; index++)
        {
            var register = random.Next(2, 8);
            var other = random.Next(2, 8);
            switch (random.Next(5))
            {
                case 0:
                    words.Add(Branch(9, register, other, random.Next(-100, 100)));
                    break;
                case 1:
                    words.Add(Branch(43, 29, register, random.Next(16) * 4));
                    break;
                case 2:
                    words.Add(Branch(35, 29, register, random.Next(16) * 4));
                    words.Add(0);
                    break;
                case 3:
                    words.Add((uint)(register << 21 | other << 16 | random.Next(2, 8) << 11 | 0x21));
                    break;
                default:
                    words.Add(Branch(random.Next(4, 6), register, other, random.Next(1, 14)));
                    words.Add(Branch(9, other, register, random.Next(-5, 5)));
                    break;
            }

            if (index % 13 == 12)
            {
                words.Add(Branch(7, 8, 0, -random.Next(4, Math.Min(20, words.Count - 1))));
                words.Add(Branch(9, 8, 8, -1));
            }
        }

        words.AddRange(Enumerable.Repeat(0u, 16));
        words.Add(0x03E00008);
        words.Add(0);
        return [.. words];
    }

    [Test]
    public void structured_program_should_match_block_by_block_execution()
    {
        for (var seed = 0; seed < 60; seed++)
        {
            // Arrange
            var words = RandomProgram(new Random(seed));
            var program = (IRecompiledProgram)Activator.CreateInstance(Load(Generate(words).Files).GetType("RecompiledGame.RecompiledProgram")!)!;
            var expected = Machine(words, new Clock());
            var actual = Machine(words, new Clock());
            program.Register(actual.Code);

            // Act
            Run(expected.Cpu, expected.Code, 100000);
            var generated = Run(actual.Cpu, actual.Code, 100000);

            // Assert
            var because = $"seed {seed} runs the same program";
            generated.Should().BePositive(because);
            actual.Code.CompiledOnDemand.Should().Be(0, because);
            foreach (var field in typeof(Cpu).GetFields().Where(field => field.FieldType == typeof(uint)))
            {
                field.GetValue(actual.Cpu).Should().Be(field.GetValue(expected.Cpu), $"{because} and {field.Name} must agree");
            }

            actual.Cpu.Cycles.Should().Be(expected.Cpu.Cycles, because);
            actual.Memory.AsSpan().SequenceEqual(expected.Memory).Should().BeTrue(because);
        }
    }

    [Test]
    public void counted_loop_should_become_a_while_loop_with_a_choice()
    {
        // Arrange
        uint[] words = [0x24020000, 0x24030005, Branch(4, 2, 3, 3), 0, 0x24840002, 0x24420000, 0x24420001, Branch(5, 2, 3, -6), 0, 0x03E00008, 0];

        // Act
        var source = Functions(Generate(words));

        // Assert
        source.Should().Contain("while (true)").And.Contain("if (cpu.V0 != cpu.V1)").And.Contain("break;").And.NotContain("goto");
    }

    [Test]
    public void waiting_loop_should_leave_when_a_device_needs_time()
    {
        // Arrange
        uint[] words = [0x3C048002, 0x8C820000, 0, Branch(4, 2, 0, -3), 0, 0x03E00008, 0];
        var program = (IRecompiledProgram)Activator.CreateInstance(Load(Generate(words).Files).GetType("RecompiledGame.RecompiledProgram")!)!;
        var clock = new Clock { NextEvent = 1000 };
        var machine = Machine(words, clock);
        program.Register(machine.Code);

        // Act
        Run(machine.Cpu, machine.Code, 2);
        var paused = machine.Cpu.ProgramCounter;
        machine.Cpu.Write32(Data, 1);
        Run(machine.Cpu, machine.Code, 1);

        // Assert
        paused.Should().Be(Start + 4);
        machine.Cpu.ProgramCounter.Should().Be(0x80000000);
    }

    [Test]
    public void hook_inside_a_function_should_still_run()
    {
        // Arrange
        uint[] words = [Branch(4, 4, 0, 2), 0, 0x24020001, 0x24420001, 0x03E00008, 0];
        var program = (IRecompiledProgram)Activator.CreateInstance(Load(Generate(words).Files).GetType("RecompiledGame.RecompiledProgram")!)!;
        var machine = Machine(words, new Clock());
        program.Register(machine.Code);
        var calls = 0;
        machine.Code.Hook(Start + 12, _ =>
        {
            calls++;
            return null;
        });

        // Act
        Run(machine.Cpu, machine.Code, 10);

        // Assert
        calls.Should().Be(1);
    }

    [Test]
    public void jump_table_should_become_a_switch()
    {
        // Arrange
        var table = Start + 0x40;
        uint[] words =
        [
            0x00041080, 0x3C018001, 0x00220821, 0x8C220040, 0, 0x00400008, 0,
            0x03E00008, 0x24020007, 0x03E00008, 0x24020008, 0x27BDFFF8, 0x03E00008, 0, 0, 0, Start + 28, Start + 36
        ];

        // Act
        var program = Generate(words);

        // Assert
        Functions(program).Should().Contain("switch (cpu.V0)").And.Contain($"case 0x{Start + 28:X8}u:").And.Contain($"case 0x{Start + 36:X8}u:");
        new Ps1Pipeline().Compile(Executable(words)).Program.Tables.Should().ContainSingle().Which.Address.Should().Be(table);
    }

    [Test]
    public void program_loaded_later_should_be_found_by_the_trace_and_generated_beside_the_boot_program()
    {
        // Arrange
        uint[] boot = [0x3C048002, 0x8C820010, 0, 0x24420003, 0xAC820010, 0x03E00008, 0];
        uint[] later = [0x3C048002, 0x8C820010, 0, 0x24420003, 0xAC820010, Branch(4, 0, 0, 1), 0, 0x03E00008, 0x24030009];
        var image = new ProgramImage(Executable(boot));
        var trace = new LoadedCodeTrace(image);
        var machine = Machine(later, new Clock());
        machine.Code.Compiled += trace.Record;
        Run(machine.Cpu, machine.Code, 10);

        // Act
        trace.Collect(machine.Memory);
        var pipeline = new Ps1Pipeline();
        var part = new ProgramWriter("Loaded01").Write(pipeline.Compile(trace.Images.Single()));
        var main = new ProgramWriter().Write(pipeline.Compile(image, trace.ProgramEntries), ["Loaded01"]);
        var program = (IRecompiledProgram)Activator.CreateInstance(Load(main.Files.Concat(part.Files).ToDictionary()).GetType("RecompiledGame.RecompiledProgram")!)!;
        var played = Machine(later, new Clock());
        program.Register(played.Code);
        Run(played.Cpu, played.Code, 10);

        // Assert
        part.Files.Keys.Should().Contain(path => path.StartsWith("Recompiled/Loaded01/Functions/"));
        program.AmountTargets.Should().Equal("amount.ram-80020010.u32.add-3/1");
        played.Code.CompiledOnDemand.Should().Be(0);
        played.Cpu.V1.Should().Be(9);
        played.Cpu.Read32(Data + 16).Should().Be(3);
    }

    [Test]
    public void amount_should_be_a_named_field_a_rule_and_a_mod_target()
    {
        // Arrange
        uint[] words = [0x3C048002, 0x8C820010, 0, 0x24420003, 0xAC820010, 0x03E00008, 0];
        var written = Generate(words);
        var program = (IRecompiledProgram)Activator.CreateInstance(Load(written.Files).GetType("RecompiledGame.RecompiledProgram")!)!;
        var machine = Machine(words, new Clock());
        program.Register(machine.Code);
        program.BindAmounts((_, original, _) => original * 10);

        // Act
        Run(machine.Cpu, machine.Code, 10);

        // Assert
        Functions(written).Should().Contain("cpu.Read32(Ram.Word80020010)").And.Contain("cpu.V0 + Amounts.Update8001000C.Amount");
        program.AmountTargets.Should().Equal("amount.ram-80020010.u32.add-3/1");
        machine.Cpu.Read32(Data + 16).Should().Be(30);
    }
}
