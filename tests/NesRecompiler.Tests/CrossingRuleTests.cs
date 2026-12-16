using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void crossing_should_run_the_recovered_decision_and_preserve_short_circuit_reads_flags_and_timed_exits()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A52049098520A520C9089008A521C908B002E6224C1480"));
        var files = Trace(cartridge, 1);
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var generated = CompileGameSources(files);

        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
            IRecompiledProgram program, byte previous, byte current, int cut)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x20, (byte)(previous ^ 9));
            console.Write(0x21, current);
            while (console.Cycles < DendyConsole.FirstFrameCycles - cut)
            {
                console.Read(0);
            }
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.BusAccessed += bus.Add;
            console.Cpu.RuleCompleted += visits.Add;
            console.RunFrame(program);
            for (var step = 0; step < 12 && console.Cpu.ProgramCounter != 0x8014; step++)
            {
                program.Step(console.Cpu);
            }
            return (console, bus, visits);
        }

        // Act
        var source = files["Rules/Crossing_00006_8006/Crossing.cs"];
        files["Rules/Crossing_00006_8006/Edit.cs"] = """
            namespace Recovered.Crossing_00006_8006;

            public sealed partial class Crossing
            {
                partial void Adjust(byte previous, byte current, ref bool crossed)
                {
                    if (current == 7)
                    {
                        crossed = false;
                    }
                }
            }
            """;
        var edited = CompileGameSources(files);

        // Assert
        Assert.That(source, Does.Contain("previous >= Limit && current < Limit").And.Not.Contain("NesRecompiler"));
        Assert.That(files["Rules/README.txt"], Does.Contain("Rules/Crossing_00006_8006/Crossing.cs"));
        Assert.That(files["decisions.tsv"], Does.Contain("Crossing_00006_8006\tCurrent\t800C"));
        Assert.That(Run(generated, 8, 7, 40).Console.Peek(0x22), Is.EqualTo(1));
        Assert.That(Run(edited, 8, 7, 40).Console.Peek(0x22), Is.Zero);
        Assert.That(Run(edited, 8, 6, 40).Console.Peek(0x22), Is.EqualTo(1));
        Assert.That(Run(edited, 7, 6, 40).Bus.Any(access => access.Address == 0x21), Is.False);
        Assert.That(Run(edited, 8, 7, 40).Visits, Does.Contain(
            new RuleVisit(0x8006, 6, "Crossing_00006_8006.Crossing.FellBelow", "Called")));
        foreach (var (previous, current) in new (byte, byte)[] { (7, 0), (8, 7), (9, 8), (255, 255), (255, 0) })
        {
            foreach (var cut in new[] { 8, 11, 13, 15, 18, 20, 22, 25, 40 })
            {
                var expected = Run(timed, previous, current, cut);
                var actual = Run(generated, previous, current, cut);
                Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            }
        }
    }

    [Test]
    public void crossing_should_require_distinct_fields_matching_limits_and_a_shared_forward_exit()
    {
        // Arrange
        var fixture = new InstructionFixture();
        var code = Convert.FromHexString("A9098520A520C9089008A521C908B002E6224C1280");
        var inputs = new List<byte[]>();
        foreach (var (address, value) in new (int, byte)[] { (11, 0x20), (13, 9), (9, 6), (14, 0x90) })
        {
            var changed = code.ToArray();
            changed[address] = value;
            inputs.Add(changed);
        }

        // Act
        var recovered = Trace(fixture.Cartridge(code), 1);
        var rejected = inputs.Select(bytes => Trace(fixture.Cartridge(bytes), 1)).ToList();

        // Assert
        Assert.That(recovered.Keys, Does.Contain("Rules/Crossing_00004_8004/Crossing.cs"));
        foreach (var files in rejected)
        {
            Assert.That(files.Keys, Has.None.EndsWith("/Crossing.cs"));
        }
    }
}
