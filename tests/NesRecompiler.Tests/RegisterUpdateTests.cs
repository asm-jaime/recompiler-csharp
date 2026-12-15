using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void dendy_counter_should_keep_page_crossing_reads_and_resume_on_the_live_flag_inside_the_loop()
    {
        // Arrange
        var bytes = new byte[0x104];
        Convert.FromHexString("4CFE80").CopyTo(bytes, 0);
        Convert.FromHexString("CAD0FD4C0181").CopyTo(bytes, 0xFE);
        var cartridge = Cartridge(Convert.ToHexString(bytes));
        var files = Trace(cartridge, 1);
        var game = CompileGameSources(files);
        var baseline = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        (CpuState[] Steps, BusAccess[] Accesses, RuleVisit[] Visits) Run(IRecompiledProgram program, ushort entry, byte status)
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            var machine = new RecompiledMachine(bus, new CpuState(entry, 0xFD, 0, 2, 3, status));
            var steps = new List<CpuState>();
            var accesses = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            machine.BusAccessed += accesses.Add;
            machine.RuleCompleted += visits.Add;
            do
            {
                program.Step(machine);
                steps.Add(machine.State);
            }
            while (machine.ProgramCounter != 0x8101 && steps.Count < 8);
            return (steps.ToArray(), accesses.ToArray(), visits.ToArray());
        }

        // Act
        var actual = Run(game, 0x80FE, 0x65);
        var expected = Run(baseline, 0x80FE, 0x65);
        var resumed = Run(game, 0x80FF, 0x67);

        // Assert
        Assert.That(actual.Steps, Is.EqualTo(expected.Steps).And.Length.EqualTo(4));
        Assert.That(actual.Accesses, Is.EqualTo(expected.Accesses).And.Length.EqualTo(10));
        Assert.That(actual.Accesses[5].Address, Is.EqualTo(0x81FE));
        Assert.That(actual.Visits.Select(visit => visit.Rule), Is.EqualTo(new[]
        {
            "Counter_000FE_80FE.Update", "Counter_000FE_80FE.Repeat",
            "Counter_000FE_80FE.Update", "Counter_000FE_80FE.Repeat"
        }));
        Assert.That(resumed.Steps.Single().X, Is.EqualTo(2));
        Assert.That(resumed.Visits.Single().Rule, Does.EndWith(".Repeat"));
        const string path = "Rules/Counter_000FE_80FE/Counter.cs";
        Assert.That(((IRuleMap)game).RuleLocations.Select(location => location.Source), Is.All.EqualTo(path));
        files[path] = files[path].Replace("value - 1", "value - 2");
        var edited = Run(CompileGameSources(files), 0x80FE, 0x65);
        Assert.That(edited.Steps.Length, Is.EqualTo(2));
        Assert.That(edited.Steps.Last(), Is.EqualTo(actual.Steps.Last()));
    }

    [Test]
    public void dendy_polling_should_run_the_recovered_bit_and_repeat_test_at_separate_boundaries()
    {
        // Arrange
        var cartridge = Cartridge("ad 02 20 29 80 f0 f9 4c 00 80");
        var files = Trace(cartridge, 2);
        var game = CompileGameSources(files);
        var baseline = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        (CpuState[] Steps, BusAccess[] Accesses, RuleVisit[] Visits) Run(IRecompiledProgram program,
            ushort entry = 0x8000, byte status = 0x24)
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            var machine = new RecompiledMachine(bus, new CpuState(entry, 0xFD, 0, 1, 2, status));
            var steps = new List<CpuState>();
            var accesses = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            machine.BusAccessed += accesses.Add;
            machine.RuleCompleted += visits.Add;
            bus.Memory[0x2002] = 0x40;
            do
            {
                program.Step(machine);
                steps.Add(machine.State);
                bus.Memory[0x2002] = 0x80;
            }
            while (machine.ProgramCounter != 0x8007 && steps.Count < 8);
            return (steps.ToArray(), accesses.ToArray(), visits.ToArray());
        }

        // Act
        var actual = Run(game);
        var expected = Run(baseline);

        // Assert
        Assert.That(actual.Steps, Is.EqualTo(expected.Steps).And.Length.EqualTo(6));
        Assert.That(actual.Accesses, Is.EqualTo(expected.Accesses));
        Assert.That(actual.Visits.Select(item => item.Rule), Is.EqualTo(new[]
        {
            "Poll_00000_8000.Bit", "Poll_00000_8000.KeepWaiting",
            "Poll_00000_8000.Bit", "Poll_00000_8000.KeepWaiting"
        }));
        Assert.That(Run(game, 0x8005).Steps.Length, Is.EqualTo(1));
        Assert.That(Run(game, 0x8005, 0x26).Steps.Length, Is.EqualTo(4));
        const string path = "Rules/Poll_00000_8000/Poll.cs";
        Assert.That(files["Rules/README.txt"], Does.Contain(path).And.Contain("ReadsUntilReady"));
        files[path] = files[path].Replace("Bit => 7", "Bit => 6");
        var edited = Run(CompileGameSources(files));
        Assert.That(edited.Steps.Length, Is.EqualTo(3));
        Assert.That(edited.Steps.Last().Accumulator, Is.EqualTo(0x40));
    }

    [Test]
    public void nes_choice_should_execute_editable_arms_and_preserve_interior_entry_and_bus_order()
    {
        // Arrange
        var cartridge = Cartridge("a5 20 f0 05 a9 04 4c 0b 80 a9 05 85 21 e6 20 4c 00 80");
        var files = Trace(cartridge, 1);
        var baseline = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var game = CompileGameSources(files);
        (byte Stored, CpuState[] States, BusAccess[] Bus, RuleVisit[] Visits) Run(
            IRecompiledProgram program, byte value, ushort entry = 0x8000)
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            bus.Memory[0x20] = value;
            var machine = new RecompiledMachine(bus, new CpuState(entry, 0xFD, 77, 0, 0, 0x24));
            var states = new List<CpuState>();
            var accesses = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            machine.BusAccessed += accesses.Add;
            machine.RuleCompleted += visits.Add;
            do
            {
                program.Step(machine);
                states.Add(machine.State);
            }
            while (machine.ProgramCounter != 0x800D && states.Count < 6);
            return (bus.Memory[0x21], states.ToArray(), accesses.ToArray(), visits.ToArray());
        }

        // Act
        var zero = Run(game, 0);
        var nonzero = Run(game, 1);
        var resume = Run(game, 0, 0x800B);

        // Assert
        Assert.That(zero.Visits.Select(visit => visit.Rule), Is.EqualTo(new[]
        {
            "Choice_00002_8002.UseZeroValue", "Choice_00002_8002.WhenZero"
        }));
        Assert.That(nonzero.Visits.Last().Rule, Does.EndWith(".WhenNonzero"));
        Assert.That(files["Rules/README.txt"], Does.Contain("Choice.cs").And.Contain("WhenZero"));
        Assert.That((zero.Stored, nonzero.Stored, resume.Stored), Is.EqualTo((5, 4, 77)));
        Assert.That(resume.Visits, Is.Empty);
        foreach (var input in new byte[] { 0, 1, 255 })
        {
            var expected = Run(baseline, input);
            var actual = Run(game, input);
            Assert.That(actual.States, Is.EqualTo(expected.States));
            Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
        }
        const string path = "Rules/Choice_00002_8002/Choice.cs";
        files[path] = files[path].Replace("WhenZero => 5", "WhenZero => 7");
        var edited = CompileGameSources(files);
        Assert.That(Run(edited, 0).Stored, Is.EqualTo(7));
        Assert.That(Run(edited, 1).Stored, Is.EqualTo(4));
        Assert.That(Run(edited, 1, 0x8009).Stored, Is.EqualTo(7));
        Assert.That(Run(edited, 0, 0x800B).Stored, Is.EqualTo(77));
    }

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
