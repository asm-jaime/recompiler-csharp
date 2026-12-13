using System.IO.Compression;
using System.Text.Json;
using NesRecompiler.Decoding;
using NesRecompiler.Reference;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler.Tests;

internal sealed class InstructionVectors(byte opcode)
{
    public int CheckGenerated(int instructionSize)
    {
        using var vectors = ReadVectors();
        return CheckGenerated(vectors.RootElement, CompileCases(vectors.RootElement, instructionSize));
    }

    public int CheckGeneratedRelative()
    {
        using var vectors = ReadVectors();
        var image = new NromImage();
        for (var offset = 0; offset < 256; offset++)
        {
            image.Bytes[image.ProgramStart + 2 * offset] = opcode;
            image.Bytes[image.ProgramStart + 2 * offset + 1] = (byte)offset;
        }
        var decoder = new InstructionDecoder(NromCartridge.FromINes(image.Bytes));
        var writer = new InstructionWriter();
        var statements = Enumerable.Range(0, 256).Select(offset =>
        {
            var instruction = decoder.Decode((ushort)(0x8000 + 2 * offset));
            return $"case {offset}: {writer.Write(instruction)} break;";
        });
        var run = new SourceCompiler().CompileSteps($$"""
            switch (index)
            {
                {{string.Join(Environment.NewLine, statements)}}
            }
            """);
        var offsets = vectors.RootElement.EnumerateArray()
            .Select(test => InstructionByte(test.GetProperty("initial"), 1)).ToArray();
        return CheckGenerated(vectors.RootElement, (index, machine) => run(offsets[index], machine));
    }

    private int CheckGenerated(JsonElement cases, Action<int, RecompiledMachine> run)
    {
        return CheckVectors(cases, (index, bus, initial, trace) =>
        {
            var machine = new RecompiledMachine(bus, initial);
            machine.BusAccessed += trace.Add;
            run(index, machine);
            return machine.State;
        });
    }

    private byte InstructionByte(JsonElement initial, int index)
    {
        var address = (ushort)(initial.GetProperty("pc").GetUInt16() + index);
        var ram = initial.GetProperty("ram");
        return ram.EnumerateArray().Single(pair => pair[0].GetUInt16() == address)[1].GetByte();
    }

    public int CheckDecoded(JsonElement cases)
    {
        var image = new NromImage(2);
        var count = cases.GetArrayLength();
        var offset = image.ProgramStart;
        foreach (var test in cases.EnumerateArray())
        {
            var state = test.GetProperty("initial");
            var pc = state.GetProperty("pc").GetUInt16();
            foreach (var entry in state.GetProperty("ram").EnumerateArray())
            {
                var index = (ushort)(entry[0].GetUInt16() - pc);
                if (index < 3)
                {
                    image.Bytes[offset + index] = entry[1].GetByte();
                }
            }
            offset += 3;
        }
        var decoder = new InstructionDecoder(NromCartridge.FromINes(image.Bytes));
        var instructions = Enumerable.Range(0, count)
            .Select(index => decoder.Decode((ushort)(0x8000 + index * 3))).ToArray();
        var unique = instructions.DistinctBy(i => (i.Opcode, i.Operand)).ToArray();
        var slots = unique.Select((i, index) => (i.Opcode, i.Operand, index))
            .ToDictionary(item => (item.Opcode, item.Operand), item => item.index);
        var run = CompileBatch(unique);
        return CheckGenerated(cases, (index, machine) =>
        {
            var instruction = instructions[index];
            run(slots[(instruction.Opcode, instruction.Operand)], machine);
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
            for (var index = 0; index < instructionSize; index++)
            {
                image.Bytes[offset++] = InstructionByte(initial, index);
            }
            if (instructionSize == 1)
            {
                break;
            }
        }
        byte[] loop = [0x4C, 0x00, 0x80];
        loop.CopyTo(image.Bytes, offset);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var count = cases.GetArrayLength();
        IReadOnlyList<Instruction> instructions;
        if (opcode == 0x20)
        {
            var decoder = new InstructionDecoder(cartridge);
            instructions = Enumerable.Range(0, count)
                .Select(index => decoder.Decode((ushort)(0x8000 + index * instructionSize))).ToArray();
        }
        else
        {
            instructions = new NesPipeline().Compile(cartridge).Instructions;
            if (instructionSize > 1)
            {
                Assert.That(instructions.Count, Is.EqualTo(count + 1));
            }
        }
        var writer = new InstructionWriter();
        if (instructionSize == 1)
        {
            var statement = writer.Write(instructions[0]);
            return new SourceCompiler().CompileSteps(statement);
        }

        return CompileBatch(instructions.Take(count));
    }

    private Action<int, RecompiledMachine> CompileBatch(IEnumerable<Instruction> instructions)
    {
        var writer = new InstructionWriter();
        const int batchSize = 128;
        var batches = instructions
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
        return CheckReference(vectors.RootElement);
    }

    public int CheckReference(JsonElement cases)
    {
        var cpu = new ReferenceCpu();
        return CheckVectors(cases, (_, bus, initial, trace) =>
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
            var name = $"case {count} ({test.GetProperty("name").GetString()})";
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
