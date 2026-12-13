using System.IO.Compression;
using System.Text.Json;
using NesRecompiler.Reference;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler.Tests;

internal sealed class InstructionVectors(byte opcode)
{
    public int CheckGenerated(int instructionSize)
    {
        using var vectors = ReadVectors();
        var cases = vectors.RootElement;
        var run = CompileCases(cases, instructionSize);
        return CheckVectors(cases, (index, bus, initial, trace) =>
        {
            var machine = new RecompiledMachine(bus, initial);
            machine.BusAccessed += trace.Add;
            run(index, machine);
            return machine.State;
        });
    }

    private Action<int, RecompiledMachine> CompileCases(JsonElement cases, int instructionSize)
    {
        var image = new NromImage(2);
        image.Bytes[0x800D] = 0x80;
        var offset = image.ProgramStart;
        foreach (var test in cases.EnumerateArray())
        {
            var initial = test.GetProperty("initial");
            var pc = initial.GetProperty("pc").GetUInt16();
            var ram = initial.GetProperty("ram");
            for (var index = 0; index < instructionSize; index++)
            {
                var address = (ushort)(pc + index);
                var entry = ram.EnumerateArray().Single(pair => pair[0].GetUInt16() == address);
                image.Bytes[offset++] = entry[1].GetByte();
            }
            if (instructionSize == 1)
            {
                break;
            }
        }
        byte[] loop = [0x4C, 0x00, 0x80];
        loop.CopyTo(image.Bytes, offset);
        var instructions = new NesPipeline().Compile(NromCartridge.FromINes(image.Bytes)).Instructions;
        var writer = new InstructionWriter();
        if (instructionSize == 1)
        {
            var statement = writer.Write(instructions[0]);
            return new SourceCompiler().CompileSteps(statement);
        }

        Assert.That(instructions.Count, Is.EqualTo(cases.GetArrayLength() + 1));
        const int batchSize = 128;
        var batches = instructions.Take(cases.GetArrayLength())
            .Select((instruction, index) => $"case {index}: {writer.Write(instruction)} break;")
            .Chunk(batchSize).ToArray();
        var calls = batches.Select((_, batch) => $"case {batch}: Run{batch}(); break;");
        var methods = batches.Select((statements, batch) => $$"""
            void Run{{batch}}()
            {
                switch (index)
                {
                    {{string.Join(Environment.NewLine, statements)}}
                }
            }
            """);
        return new SourceCompiler().CompileSteps($$"""
            switch (index / {{batchSize}})
            {
                {{string.Join(Environment.NewLine, calls)}}
            }
            {{string.Join(Environment.NewLine, methods)}}
            """);
    }

    public int CheckReference()
    {
        using var vectors = ReadVectors();
        var cpu = new ReferenceCpu();
        return CheckVectors(vectors.RootElement, (_, bus, initial, trace) =>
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
            }, (address, value) =>
            {
                bus.Write(address, value);
                trace.Add(new BusAccess(trace.Count + 1, BusAccessKind.Write, address, value));
            });
            return new CpuState(cpu.ProgramCounter, cpu.StackPointer, cpu.Accumulator, cpu.X, cpu.Y, cpu.Status);
        });
    }

    private int CheckVectors(JsonElement cases, Func<int, FlatBus, CpuState, List<BusAccess>, CpuState> execute)
    {
        var bus = new FlatBus();
        var trace = new List<BusAccess>();
        var count = 0;
        foreach (var test in cases.EnumerateArray())
        {
            count++;
            var name = $"${opcode:X2} case {count} ({test.GetProperty("name").GetString()})";
            var initial = test.GetProperty("initial");
            var final = test.GetProperty("final");
            trace.Clear();
            Array.Clear(bus.Memory);
            foreach (var entry in initial.GetProperty("ram").EnumerateArray())
            {
                bus.Memory[entry[0].GetUInt16()] = entry[1].GetByte();
            }

            var actual = execute(count - 1, bus, Registers(initial), trace);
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

    public JsonDocument ReadVectors()
    {
        var file = Path.Combine(TestContext.CurrentContext.TestDirectory, "nes6502", $"{opcode:x2}.json.gz");
        using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        return JsonDocument.Parse(stream);
    }

    private CpuState Registers(JsonElement state) => new(
        state.GetProperty("pc").GetUInt16(), state.GetProperty("s").GetByte(),
        state.GetProperty("a").GetByte(), state.GetProperty("x").GetByte(),
        state.GetProperty("y").GetByte(), state.GetProperty("p").GetByte());

    public BusAccess[] ExpectedTrace(JsonElement test)
    {
        return test.GetProperty("cycles").EnumerateArray().Select((cycle, index) =>
            new BusAccess(index + 1, Enum.Parse<BusAccessKind>(cycle[2].GetString()!, true),
                cycle[0].GetUInt16(), cycle[1].GetByte())).ToArray();
    }

    public string? FirstDifference(string name, IReadOnlyList<BusAccess> expected, IReadOnlyList<BusAccess> actual)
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
