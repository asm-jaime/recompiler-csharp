using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void nes_register_update_should_execute_the_portable_arithmetic_and_keep_live_carry_on_resume()
    {
        // Arrange
        var cartridge = Cartridge("a5 20 18 69 04 85 20 a5 21 38 e9 03 85 21 4c 00 80");
        var files = Trace(cartridge, 1);
        var original = CompileGameSources(files);
        var baseline = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        foreach (var path in files.Keys.Where(path => path.StartsWith("Rules/")).ToArray())
        {
            files[path] = files[path].Replace("value + Amount", "value + 2").Replace("value - Amount", "value - 5");
        }
        var edited = CompileGameSources(files);
        (byte First, byte Second, CpuState[] States, BusAccess[] Bus) Run(
            IRecompiledProgram game, ushort entry = 0x8000, byte status = 0x24, int steps = 8)
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            bus.Memory[0x20] = 0xFE;
            bus.Memory[0x21] = 0x80;
            var machine = new RecompiledMachine(bus, new CpuState(entry, 0xFD, 9, 1, 5, status));
            var states = new List<CpuState>();
            var accesses = new List<BusAccess>();
            machine.BusAccessed += accesses.Add;
            for (var step = 0; step < steps; step++)
            {
                game.Step(machine);
                states.Add(machine.State);
            }
            return (bus.Memory[0x20], bus.Memory[0x21], states.ToArray(), accesses.ToArray());
        }

        // Act
        var clean = Run(original);
        var changed = Run(edited);
        var carry = Run(edited, 0x8003, 0x25, 2);
        var borrow = Run(edited, 0x800A, 0x24, 2);

        // Assert
        var expected = Run(baseline);
        Assert.That(clean.States, Is.EqualTo(expected.States));
        Assert.That(clean.Bus, Is.EqualTo(expected.Bus));
        Assert.That((clean.First, clean.Second), Is.EqualTo((2, 125)));
        Assert.That((changed.First, changed.Second), Is.EqualTo((0, 123)));
        Assert.That(changed.States[2].Status, Is.EqualTo(0x27));
        Assert.That(changed.States[6].Status, Is.EqualTo(0x65));
        Assert.That(carry.First, Is.EqualTo(14));
        Assert.That(borrow.Second, Is.EqualTo(5));
        Assert.That(carry.Bus, Is.EqualTo(Run(baseline, 0x8003, 0x25, 2).Bus));
        Assert.That(borrow.Bus, Is.EqualTo(Run(baseline, 0x800A, 0x24, 2).Bus));
    }
}
