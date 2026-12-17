using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void bypass_request_should_skip_the_position_read_and_preserve_the_optional_reload_and_timed_exits()
    {
        // Arrange
        var fixture = new InstructionFixture();
        foreach (var (exit, reload) in new[] { ("10", "04"), ("12", "06A522") })
        {
            var cartridge = fixture.Cartridge(Convert.FromHexString(
                $"A52049808520E621E622A5202980F0{exit}A522C903F006A521C909F0{reload}A9048523" +
                "EAEAEAEAEAEAEAEAEAEAEAEAEAEAEAEAEAEA4C0080"));
            var files = Trace(cartridge, 1);
            var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var generated = CompileGameSources(files);
            var target = 0x8010 + Convert.ToInt32(exit, 16);

            (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
                IRecompiledProgram program, byte buttons, byte current, byte position, int cut = 50)
            {
                var console = DendyConsole.PowerOn(cartridge);
                console.Write(0x20, (byte)(buttons ^ 0x80));
                console.Write(0x21, unchecked((byte)(position - 1)));
                console.Write(0x22, unchecked((byte)(current - 1)));
                console.Write(0x23, 7);
                while (console.Cycles < DendyConsole.FirstFrameCycles - cut)
                {
                    console.Read(0);
                }
                var bus = new List<BusAccess>();
                var visits = new List<RuleVisit>();
                console.Cpu.BusAccessed += bus.Add;
                console.Cpu.RuleCompleted += visits.Add;
                console.RunFrame(program);
                for (var step = 0; step < 18 && console.Cpu.ProgramCounter < target; step++)
                {
                    program.Step(console.Cpu);
                }
                return (console, bus, visits);
            }

            // Act
            var source = files["Rules/Request_0000A_800A/Request.cs"];
            files["Rules/Request_0000A_800A/Edit.cs"] = """
                namespace Recovered.Request_0000A_800A;

                public sealed partial class Request
                {
                    partial void Adjust(byte buttons, byte current, byte? position, ref byte? request)
                    {
                        if (current == 3)
                        {
                            request = null;
                        }
                        if (position == 8)
                        {
                            request = 6;
                        }
                    }
                }
                """;
            var edited = CompileGameSources(files);

            // Assert
            Assert.That(source, Does.Contain("current == Bypass").And.Not.Contain("NesRecompiler"));
            Assert.That(files["decisions.tsv"], Does.Contain("Request_0000A_800A\tBypass\t8014"));
            Assert.That(files["Rules/README.txt"], Does.Contain("Rules/Request_0000A_800A/Request.cs"));
            var reversed = Run(generated, 128, 3, 9);
            Assert.That(reversed.Console.Peek(0x23), Is.EqualTo(4));
            Assert.That(reversed.Visits, Does.Contain(
                new RuleVisit(0x800A, 10, "Request_0000A_800A.Request.Choose", "Called")));
            Assert.That(reversed.Bus.Count(access => access.Address == 0x21 && access.Kind == BusAccessKind.Read), Is.EqualTo(1));
            Assert.That(Run(generated, 128, 2, 9).Console.Peek(0x23), Is.EqualTo(7));
            Assert.That(Run(generated, 128, 2, 8).Console.Peek(0x23), Is.EqualTo(4));
            Assert.That(Run(edited, 128, 3, 8).Console.Peek(0x23), Is.EqualTo(7));
            Assert.That(Run(edited, 128, 2, 8).Console.Peek(0x23), Is.EqualTo(6));
            foreach (var (buttons, current, position) in new (byte, byte, byte)[]
                     { (0, 3, 8), (1, 2, 9), (128, 3, 9), (128, 2, 9), (255, 2, 8), (255, 255, 0) })
            {
                foreach (var cut in new[] { 18, 21, 23, 25, 28, 30, 32, 33, 35, 37, 39, 41, 42, 44, 47, 50 })
                {
                    var expected = Run(timed, buttons, current, position, cut);
                    var actual = Run(generated, buttons, current, position, cut);
                    Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                    Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
                }
            }
        }
    }

    [Test]
    public void bypass_request_should_require_both_paths_the_same_exit_and_a_matching_reload()
    {
        // Arrange
        var fixture = new InstructionFixture();
        var code = Convert.FromHexString("A52049808520E621E622A5202980F012A522C903F006A521C909F006A522A90485234C0080");
        var inputs = new List<byte[]>();
        foreach (var (index, value) in new (int, byte)[] { (13, 0x81), (15, 16), (19, 2), (21, 8), (23, 0x22), (27, 4), (29, 0x21), (33, 0x22) })
        {
            var changed = code.ToArray();
            changed[index] = value;
            inputs.Add(changed);
        }

        // Act
        var recovered = Trace(fixture.Cartridge(code), 1);
        var rejected = inputs.Select(bytes => Trace(fixture.Cartridge(bytes), 1)).ToList();

        // Assert
        Assert.That(recovered.Keys, Does.Contain("Rules/Request_0000A_800A/Request.cs"));
        foreach (var files in rejected)
        {
            Assert.That(files.Keys, Has.None.EndsWith("/Request.cs"));
        }
    }
}
