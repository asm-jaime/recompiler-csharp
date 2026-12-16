using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void change_should_decide_whether_to_call_and_copy_using_the_compared_values()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A9018521A521C520F007201480A52185204C048060"));
        var files = Trace(cartridge, 1);
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var generated = CompileGameSources(files);

        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(IRecompiledProgram program, byte current)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x20, current);
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.BusAccessed += bus.Add;
            console.Cpu.RuleCompleted += visits.Add;
            for (var step = 0; step < 15 && console.Cpu.ProgramCounter != 0x8011; step++)
            {
                program.Step(console.Cpu);
            }
            return (console, bus, visits);
        }

        // Act
        var source = files["Rules/Change_00008_8008/Change.cs"];
        files["Rules/Change_00008_8008/Edit.cs"] = """
            namespace Recovered.Change_00008_8008;

            public sealed partial class Change
            {
                partial void Adjust(byte requested, byte current, ref bool apply)
                {
                    if (current == 2 && requested == 1)
                    {
                        apply = false;
                    }
                }
            }
            """;
        var edited = CompileGameSources(files);

        // Assert
        Assert.That(source, Does.Contain("requested != current").And.Not.Contain("NesRecompiler"));
        Assert.That(files["Rules/README.txt"], Does.Contain("Rules/Change_00008_8008/Change.cs"));
        Assert.That(files["decisions.tsv"], Does.Contain("Change_00008_8008\tCommit\t800F"));
        foreach (var current in new byte[] { 0, 1, 2, 128, 255 })
        {
            var expected = Run(timed, current);
            var actual = Run(generated, current);
            Assert.That(actual.Console.Cpu.ProgramCounter, Is.EqualTo(0x8011));
            Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            Assert.That(actual.Visits, Does.Contain(new RuleVisit(0x8008, 8, "Change_00008_8008.Change.ShouldApply", "Called")));
        }
        Assert.That(Run(generated, 2).Console.Peek(0x20), Is.EqualTo(1));
        Assert.That(Run(edited, 2).Console.Peek(0x20), Is.EqualTo(2));
        Assert.That(Run(edited, 3).Console.Peek(0x20), Is.EqualTo(1));
    }

    [Test]
    public void change_should_require_a_distinct_request_reloaded_and_committed_before_the_skip_target()
    {
        // Arrange
        var fixture = new InstructionFixture();
        var code = Convert.FromHexString("A9018521A521C520F007201480A52185204C048060");
        var inputs = new List<byte[]>();
        foreach (var (address, value) in new (int, byte)[] { (7, 0x21), (14, 0x22), (16, 0x22), (9, 5), (8, 0xD0) })
        {
            var changed = code.ToArray();
            changed[address] = value;
            inputs.Add(changed);
        }

        // Act
        var recovered = Trace(fixture.Cartridge(code), 1);
        var rejected = inputs.Select(bytes => Trace(fixture.Cartridge(bytes), 1)).ToList();

        // Assert
        Assert.That(recovered.Keys, Does.Contain("Rules/Change_00008_8008/Change.cs"));
        foreach (var files in rejected)
        {
            Assert.That(files.Keys, Has.None.EndsWith("/Change.cs"));
        }
    }
}
