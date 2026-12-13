using System.IO.Compression;
using System.Text.Json;
using NesRecompiler.Reference;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler.Tests;

public sealed class SeiTests
{
    [Test]
    public void generated_sei_should_match_all_nes6502_vectors()
    {
        // Arrange
        var instruction = new NesPipeline().Compile(SeiCartridge()).Instructions[0];
        var statement = new InstructionWriter().Write(instruction);
        var program = new SourceCompiler().Compile($$"""
            using NesRecompiler.Runtime;

            public sealed class RecompiledProgram : IRecompiledProgram
            {
                public void Step(RecompiledMachine machine)
                {
                    {{statement}}
                }
            }
            """);

        // Act
        var count = CheckVectors((bus, initial, trace) =>
        {
            var machine = new RecompiledMachine(bus, initial);
            machine.BusAccessed += trace.Add;
            program.Step(machine);
            return machine.State;
        });

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_sei_should_match_all_nes6502_vectors()
    {
        // Arrange
        var cpu = new ReferenceCpu();

        // Act
        var count = CheckVectors((bus, initial, trace) =>
        {
            cpu.ProgramCounter = initial.ProgramCounter;
            cpu.StackPointer = initial.StackPointer;
            cpu.Accumulator = initial.Accumulator;
            cpu.X = initial.X;
            cpu.Y = initial.Y;
            cpu.Status = initial.Status;
            cpu.Step(address =>
            {
                var value = bus.Read(address);
                trace.Add(new BusAccess(trace.Count + 1, BusAccessKind.Read, address, value));
                return value;
            });
            return new CpuState(cpu.ProgramCounter, cpu.StackPointer, cpu.Accumulator, cpu.X, cpu.Y, cpu.Status);
        });

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void harness_should_fail_when_one_dummy_read_is_removed()
    {
        // Arrange
        using var vectors = ReadVectors();
        var test = vectors.RootElement[0];
        var incomplete = ExpectedTrace(test)[..1];

        // Act
        var difference = FirstDifference(test.GetProperty("name").GetString()!, incomplete, ExpectedTrace(test));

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

    private int CheckVectors(Func<FlatBus, CpuState, List<BusAccess>, CpuState> execute)
    {
        using var vectors = ReadVectors();
        var bus = new FlatBus();
        var trace = new List<BusAccess>();
        var count = 0;
        foreach (var test in vectors.RootElement.EnumerateArray())
        {
            count++;
            var name = $"SEI $78 case {count} ({test.GetProperty("name").GetString()})";
            var initial = test.GetProperty("initial");
            var final = test.GetProperty("final");
            trace.Clear();
            Array.Clear(bus.Memory);
            foreach (var entry in initial.GetProperty("ram").EnumerateArray())
            {
                bus.Memory[entry[0].GetUInt16()] = entry[1].GetByte();
            }

            var actual = execute(bus, Registers(initial), trace);
            var difference = FirstDifference(name, ExpectedTrace(test), trace);
            if (difference is not null)
            {
                Assert.Fail(difference);
            }
            var expected = Registers(final);
            if (actual != expected)
            {
                Assert.Fail($"{name} expected {expected}, got {actual}");
            }
            foreach (var entry in final.GetProperty("ram").EnumerateArray())
            {
                var address = entry[0].GetUInt16();
                if (bus.Memory[address] != entry[1].GetByte())
                {
                    Assert.Fail($"{name} RAM mismatch at ${address:X4}");
                }
            }
        }
        return count;
    }

    private JsonDocument ReadVectors()
    {
        var file = Path.Combine(TestContext.CurrentContext.TestDirectory, "nes6502", "78.json.gz");
        using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        return JsonDocument.Parse(stream);
    }

    private CpuState Registers(JsonElement state) => new(
        state.GetProperty("pc").GetUInt16(), state.GetProperty("s").GetByte(),
        state.GetProperty("a").GetByte(), state.GetProperty("x").GetByte(),
        state.GetProperty("y").GetByte(), state.GetProperty("p").GetByte());

    private BusAccess[] ExpectedTrace(JsonElement test)
    {
        return test.GetProperty("cycles").EnumerateArray().Select((cycle, index) =>
            new BusAccess(index + 1, Enum.Parse<BusAccessKind>(cycle[2].GetString()!, true),
                cycle[0].GetUInt16(), cycle[1].GetByte())).ToArray();
    }

    private string? FirstDifference(string name, IReadOnlyList<BusAccess> expected, IReadOnlyList<BusAccess> actual)
    {
        var shared = Math.Min(expected.Count, actual.Count);
        for (var index = 0; index < shared; index++)
        {
            if (expected[index] != actual[index])
            {
                return $"{name} cycle {index + 1}, expected {expected[index]}, got {actual[index]}";
            }
        }
        if (actual.Count > shared)
        {
            return $"{name} cycle {shared + 1}, unexpected {actual[shared]}";
        }
        if (expected.Count > shared)
        {
            return $"{name} cycle {shared + 1}, missing {expected[shared]}";
        }
        return null;
    }
}
