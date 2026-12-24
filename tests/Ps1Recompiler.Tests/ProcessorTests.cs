using System.Buffers.Binary;
using System.Reflection;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ps1Recompiler.Reference;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Tests;

public sealed class ProcessorTests
{
    private const uint Start = 0x80010000;
    private readonly string[] names =
    [
        "", "At", "V0", "V1", "A0", "A1", "A2", "A3", "T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7",
        "S0", "S1", "S2", "S3", "S4", "S5", "S6", "S7", "T8", "T9", "K0", "K1", "Gp", "Sp", "Fp", "Ra"
    ];

    private sealed class NoDevices : IDevices
    {
        public uint Read(uint address, int size)
        {
            return 0;
        }

        public void Write(uint address, uint value, int size)
        {
        }
    }

    private uint RandomInstruction(Random random)
    {
        uint Register()
        {
            return (uint)random.Next(0, 9);
        }

        int[] functions = [0, 2, 3, 4, 6, 7, 16, 17, 18, 19, 24, 25, 26, 27, 33, 35, 36, 37, 38, 39, 42, 43];
        int[] operations = [9, 10, 11, 12, 13, 14, 15];
        int[] accesses = [32, 33, 34, 35, 36, 37, 38, 40, 41, 42, 43, 46];
        switch (random.Next(3))
        {
            case 0:
                return Register() << 21 | Register() << 16 | Register() << 11 | (uint)random.Next(32) << 6 | (uint)functions[random.Next(functions.Length)];
            case 1:
                return (uint)operations[random.Next(operations.Length)] << 26 | Register() << 21 | Register() << 16 | (uint)random.Next(0x10000);
            default:
                var operation = accesses[random.Next(accesses.Length)];
                var offset = random.Next(64) * 4;
                if (operation is 32 or 36 or 40 or 34 or 38 or 42 or 46)
                {
                    offset += random.Next(4);
                }

                return (uint)operation << 26 | 29u << 21 | Register() << 16 | (uint)offset;
        }
    }

    private uint[] RandomBlock(Random random)
    {
        var words = Enumerable.Range(0, random.Next(1, 30)).Select(_ => RandomInstruction(random)).ToList();
        var first = (uint)random.Next(0, 9) << 21;
        var second = (uint)random.Next(0, 9) << 16;
        words.Add(random.Next(8) switch
        {
            0 => 4u << 26 | first | second | 16,
            1 => 5u << 26 | first | second | 16,
            2 => 6u << 26 | first | 16,
            3 => 7u << 26 | first | 0xFFF0,
            4 => 1u << 26 | first | 0x110000 | 16,
            5 => 1u << 26 | first | 16,
            6 => 3u << 26 | 0x5000,
            _ => first | 31 << 11 | 9
        });
        var delayed = RandomInstruction(random);
        while (new Instruction(delayed).IsLoad)
        {
            delayed = RandomInstruction(random);
        }

        words.Add(delayed);
        return [.. words];
    }

    private byte[] Memory(uint[] words, Random random)
    {
        var memory = new byte[Cpu.RamSize];
        random.NextBytes(memory.AsSpan(0x20000, 512));
        for (var index = 0; index < words.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x10000 + index * 4), words[index]);
        }

        return memory;
    }

    private void Compare(uint[] words, int seed, Func<Cpu, uint> run)
    {
        var random = new Random(seed);
        var memory = Memory(words, random);
        var expectedMemory = memory.ToArray();
        var reference = new ReferenceProcessor(expectedMemory);
        var cpu = new Cpu(memory, new NoDevices(), new CodeCache(memory, new byte[0x80000]));
        for (var register = 1; register < 9; register++)
        {
            var value = (uint)random.NextInt64(0x100000000);
            reference.Registers[register] = value;
            typeof(Cpu).GetField(names[register])!.SetValue(cpu, value);
        }

        reference.Registers[29] = 0x80020000;
        cpu.Sp = 0x80020000;
        var expected = reference.Run(Start, words.Length);
        var actual = run(cpu);
        var registers = Enumerable.Range(1, 31).Select(index => (uint)typeof(Cpu).GetField(names[index])!.GetValue(cpu)!);
        var because = $"seed {seed} runs {string.Join(' ', words.Select(word => $"{word:X8}"))}";
        actual.Should().Be(expected, because);
        registers.Should().Equal(reference.Registers.Skip(1), because);
        (cpu.Hi, cpu.Lo).Should().Be((reference.Hi, reference.Lo), because);
        memory.AsSpan(0x20000, 512).SequenceEqual(expectedMemory.AsSpan(0x20000, 512)).Should().BeTrue(because);
    }

    private BlockPlan Plan(uint[] words, uint address = Start)
    {
        return new BlockBuilder().Build(address, position =>
        {
            var index = (int)(position - address) / 4;
            if (index >= words.Length)
            {
                return 0;
            }

            return words[index];
        });
    }

    [Test]
    public void compiled_blocks_should_match_the_reference_processor()
    {
        for (var seed = 0; seed < 1500; seed++)
        {
            // Arrange
            var words = RandomBlock(new Random(seed));
            var plan = Plan(words);

            // Act
            var run = plan.Body.Compile();

            // Assert
            plan.Words.Should().Equal(words);
            Compare(words, seed, run);
        }
    }

    [Test]
    public void generated_source_should_match_the_reference_processor()
    {
        // Arrange
        var programs = Enumerable.Range(5000, 300).Select(seed => (Seed: seed, Words: RandomBlock(new Random(seed)))).ToArray();
        var plans = programs.Select((program, index) => Plan(program.Words, Start + (uint)index * 0x1000)).ToArray();
        var writer = new BlockWriter();
        var source = "using Ps1Recompiler.Runtime.Processor;\npublic sealed class Generated\n{\n"
            + string.Concat(programs.Select(program => writer.Write(Plan(program.Words)).Replace($"Block{Start:X8}", $"Block{program.Seed}").Replace("private", "public"))) + "}\n";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("generated", [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();

        // Act
        var result = compilation.Emit(output);

        // Assert
        plans.Should().HaveCount(300);
        result.Diagnostics.Where(entry => entry.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var type = Assembly.Load(output.ToArray()).GetType("Generated")!;
        var instance = Activator.CreateInstance(type);
        foreach (var (seed, words) in programs)
        {
            Compare(words, seed, type.GetMethod($"Block{seed}")!.CreateDelegate<Func<Cpu, uint>>(instance));
        }
    }

    [Test]
    public void code_cache_should_compile_again_after_the_program_is_overwritten()
    {
        // Arrange
        var memory = Memory([0x24020001, 0x03E00008, 0], new Random(1));
        var code = new CodeCache(memory, new byte[0x80000]);
        var cpu = new Cpu(memory, new NoDevices(), code);
        code.Find(Start).Run(cpu);
        var before = cpu.V0;

        // Act
        cpu.Write32(Start, 0x24020007);
        code.Find(Start).Run(cpu);

        // Assert
        before.Should().Be(1);
        cpu.V0.Should().Be(7);
    }

    [Test]
    public void perspective_transform_should_project_a_point_and_store_its_depth()
    {
        // Arrange
        var geometry = new GeometryEngine();
        geometry.WriteData(32, 0x1000);
        geometry.WriteData(34, 0x1000);
        geometry.WriteData(36, 0x1000);
        geometry.WriteData(39, 1000);
        geometry.WriteData(56, 160 << 16);
        geometry.WriteData(57, 120 << 16);
        geometry.WriteData(58, 500);
        geometry.WriteData(0, 100 | 50 << 16);

        // Act
        geometry.Execute(0x0180001);

        // Assert
        geometry.ReadData(14).Should().Be(210 | 145 << 16);
        geometry.ReadData(19).Should().Be(1000);
        geometry.ReadData(63).Should().Be(0);
    }
}
