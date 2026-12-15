using NesRecompiler.Reference;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void nes_game_should_run_shared_rules_and_keep_the_original_memory_cycles()
    {
        // Arrange
        var cartridge = Cartridge("""
            a2 01 a9 03 85 22
            20 17 80 d0 03 fe 00 03
            a5 22 f0 02 c6 22 4c 06 80
            bd 20 03 60
            """);
        var files = Trace(cartridge, 1);
        var original = CompileGameSources(files);
        var baseline = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        (byte Position, byte Remaining) Run(IRecompiledProgram game, byte blocked, bool compare)
        {
            FlatBus CreateBus()
            {
                var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
                cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
                bus.Memory[0x301] = 255;
                bus.Memory[0x321] = blocked;
                bus.Memory[0x22] = 3;
                return bus;
            }
            var initial = new CpuState(0x8006, 0xFD, 0x32, 1, 5, 0x25);
            var bus = CreateBus();
            var machine = new RecompiledMachine(bus, initial);
            var prior = new RecompiledMachine(CreateBus(), initial);
            var reference = new ReferenceCpu
            {
                ProgramCounter = initial.ProgramCounter, StackPointer = initial.StackPointer,
                Accumulator = initial.Accumulator, X = initial.X, Y = initial.Y, Status = initial.Status
            };
            var memory = CreateBus();
            var actual = new List<BusAccess>();
            var expected = new List<BusAccess>();
            machine.BusAccessed += actual.Add;
            for (var i = 0; i < 16 && machine.ProgramCounter != 0x8014; i++)
            {
                game.Step(machine);
                if (!compare)
                {
                    continue;
                }
                baseline.Step(prior);
                reference.Step(address =>
                {
                    var value = memory.Read(address);
                    expected.Add(new BusAccess(expected.Count + 1, BusAccessKind.Read, address, value));
                    return value;
                }, (address, value) =>
                {
                    memory.Write(address, value);
                    expected.Add(new BusAccess(expected.Count + 1, BusAccessKind.Write, address, value));
                });
                Assert.That(machine.State, Is.EqualTo(prior.State));
                Assert.That(machine.State, Is.EqualTo(new CpuState(reference.ProgramCounter, reference.StackPointer,
                    reference.Accumulator, reference.X, reference.Y, reference.Status)));
                Assert.That(machine.Cycles, Is.EqualTo(expected.Count));
                Assert.That(actual, Is.EqualTo(expected));
            }
            Assert.That(machine.ProgramCounter, Is.EqualTo(0x8014));
            return (bus.Memory[0x301], bus.Memory[0x22]);
        }

        // Act
        var free = Run(original, 0, true);
        var denied = Run(original, 5, true);
        foreach (var path in files.Keys.Where(path => path.StartsWith("Rules/")).ToArray())
        {
            files[path] = files[path].Replace("condition == 0", "condition != 0").Replace("Amount => 1", "Amount => 2");
        }
        var edited = CompileGameSources(files);

        // Assert
        Assert.That(free, Is.EqualTo((0, 2)));
        Assert.That(denied, Is.EqualTo((255, 2)));
        Assert.That(Run(edited, 0, false), Is.EqualTo((255, 1)));
        Assert.That(Run(edited, 5, false), Is.EqualTo((1, 1)));
    }
}
