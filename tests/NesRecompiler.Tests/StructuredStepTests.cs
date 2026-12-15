using NesRecompiler.Reference;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void structured_step_should_execute_both_paths_and_preserve_each_cpu_boundary()
    {
        // Arrange
        var cartridge = TwoActors();
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var files = Trace(cartridge, 4);
        var structured = CompileGameSources(files);
        const string path = "Rules/ChooseStep_00049_8049/IndexedStep.cs";

        // Act
        var below = RunLoop(cartridge, structured, 3, 4, baseline);
        var equal = RunLoop(cartridge, structured, 4, 4, baseline);
        var above = RunLoop(cartridge, structured, 5, 4, baseline);
        var wrap = RunLoop(cartridge, structured, 0, 0, baseline);
        files[path] = files[path].Replace("value < target", "value <= target");
        var edited = RunLoop(cartridge, CompileGameSources(files), 4, 4);

        // Assert
        Assert.That(below, Is.EqualTo((1, 4, 4)));
        Assert.That(equal, Is.EqualTo((255, 3, 3)));
        Assert.That(above, Is.EqualTo((255, 4, 4)));
        Assert.That(wrap, Is.EqualTo((255, 255, 255)));
        Assert.That(edited, Is.EqualTo((1, 5, 5)));
    }

    private (int Step, int Value, int Copy) RunLoop(NromCartridge cartridge, IRecompiledProgram program,
        byte value, byte target, IRecompiledProgram? baseline = null)
    {
        FlatBus CreateBus()
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            bus.Memory[0x300] = value;
            bus.Memory[0x301] = 9;
            bus.Memory[0x10] = target;
            return bus;
        }

        var initial = new CpuState(0x803A, 0xC9, 0x82, 0x31, 0x54, 0x65);
        var bus = CreateBus();
        var machine = new RecompiledMachine(bus, initial);
        var original = new RecompiledMachine(CreateBus(), initial);
        var reference = new ReferenceCpu
        {
            ProgramCounter = initial.ProgramCounter, StackPointer = initial.StackPointer,
            Accumulator = initial.Accumulator, X = initial.X, Y = initial.Y, Status = initial.Status
        };
        var memory = CreateBus();
        var expected = new List<BusAccess>();
        var actual = new List<BusAccess>();
        var prior = new List<BusAccess>();
        machine.BusAccessed += actual.Add;
        original.BusAccessed += prior.Add;
        for (var index = 0; machine.ProgramCounter != 0x8063 && index < 64; index++)
        {
            var pc = machine.ProgramCounter;
            program.Step(machine);
            if (baseline == null)
            {
                continue;
            }
            baseline.Step(original);
            reference.Step(address =>
            {
                var data = memory.Read(address);
                expected.Add(new BusAccess(expected.Count + 1, BusAccessKind.Read, address, data));
                return data;
            }, (address, data) =>
            {
                memory.Write(address, data);
                expected.Add(new BusAccess(expected.Count + 1, BusAccessKind.Write, address, data));
            });
            var state = new CpuState(reference.ProgramCounter, reference.StackPointer, reference.Accumulator,
                reference.X, reference.Y, reference.Status);
            Assert.That(machine.State, Is.EqualTo(state), $"reference after {pc:X4}");
            Assert.That(machine.State, Is.EqualTo(original.State), $"baseline after {pc:X4}");
            Assert.That(machine.Cycles, Is.EqualTo(expected.Count), $"cycles after {pc:X4}");
            Assert.That(actual, Is.EqualTo(expected), $"reference bus after {pc:X4}");
            Assert.That(actual, Is.EqualTo(prior), $"baseline bus after {pc:X4}");
        }
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8063));
        return (bus.Memory[0x310], bus.Memory[0x300], bus.Memory[0x203]);
    }
}
