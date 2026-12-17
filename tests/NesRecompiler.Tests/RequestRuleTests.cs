using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void request_should_choose_a_value_only_for_the_selected_input_away_from_the_boundary()
    {
        // Arrange
        var fixture = new InstructionFixture();
        foreach (var comparison in new[] { "C522", "C909" })
        {
            var cartridge = fixture.Cartridge(Convert.FromHexString(
                $"A52049808520E621A5202980F00AA521{comparison}F004A90485234C1880"));
            var files = Trace(cartridge, 1);
            var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var generated = CompileGameSources(files);

            (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
                IRecompiledProgram program, byte buttons, byte position, int cut)
            {
                var console = DendyConsole.PowerOn(cartridge);
                console.Write(0x20, (byte)(buttons ^ 0x80));
                console.Write(0x21, unchecked((byte)(position - 1)));
                console.Write(0x22, 9);
                console.Write(0x23, 2);
                while (console.Cycles < DendyConsole.FirstFrameCycles - cut)
                {
                    console.Read(0);
                }
                var bus = new List<BusAccess>();
                var visits = new List<RuleVisit>();
                console.Cpu.BusAccessed += bus.Add;
                console.Cpu.RuleCompleted += visits.Add;
                console.RunFrame(program);
                for (var step = 0; step < 14 && console.Cpu.ProgramCounter != 0x8018; step++)
                {
                    program.Step(console.Cpu);
                }
                return (console, bus, visits);
            }

            // Act
            var source = files["Rules/Request_00008_8008/Request.cs"];
            files["Rules/Request_00008_8008/Edit.cs"] = """
                namespace Recovered.Request_00008_8008;

                public sealed partial class Request
                {
                    partial void Adjust(byte buttons, byte position, byte boundary, ref byte? request)
                    {
                        if (position == 7)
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
            Assert.That(source, Does.Contain("position != boundary").And.Not.Contain("NesRecompiler"));
            Assert.That(files["Rules/README.txt"], Does.Contain("Rules/Request_00008_8008/Request.cs"));
            Assert.That(files["decisions.tsv"], Does.Contain("Request_00008_8008\tCommit\t8016"));
            Assert.That(Run(generated, 128, 7, 40).Console.Peek(0x23), Is.EqualTo(4));
            Assert.That(Run(edited, 128, 7, 40).Console.Peek(0x23), Is.EqualTo(2));
            Assert.That(Run(edited, 128, 8, 40).Console.Peek(0x23), Is.EqualTo(6));
            Assert.That(Run(generated, 128, 9, 40).Console.Peek(0x23), Is.EqualTo(2));
            Assert.That(Run(generated, 1, 8, 40).Bus.Any(access => access.Address == 0x22), Is.False);
            Assert.That(Run(generated, 128, 8, 40).Visits, Does.Contain(
                new RuleVisit(0x8008, 8, "Request_00008_8008.Request.Choose", "Called")));
            foreach (var (buttons, position) in new (byte, byte)[] { (0, 0), (1, 9), (128, 8), (128, 9), (255, 255) })
            {
                foreach (var cut in new[] { 13, 16, 18, 20, 23, 25, 26, 28, 30, 40 })
                {
                    var expected = Run(timed, buttons, position, cut);
                    var actual = Run(generated, buttons, position, cut);
                    Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                    Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
                }
            }
        }
    }

    [Test]
    public void request_should_require_a_single_bit_shared_exit_and_distinct_fields()
    {
        // Arrange
        var fixture = new InstructionFixture();
        var code = Convert.FromHexString("A52049808520E621A5202980F00AA521C522F004A90485234C1880");
        var inputs = new List<byte[]>();
        foreach (var (address, value) in new (int, byte)[] { (11, 0x81), (13, 8), (17, 0x21), (19, 2), (23, 0x20) })
        {
            var changed = code.ToArray();
            changed[address] = value;
            inputs.Add(changed);
        }

        // Act
        var recovered = Trace(fixture.Cartridge(code), 1);
        var rejected = inputs.Select(bytes => Trace(fixture.Cartridge(bytes), 1)).ToList();

        // Assert
        Assert.That(recovered.Keys, Does.Contain("Rules/Request_00008_8008/Request.cs"));
        foreach (var files in rejected)
        {
            Assert.That(files.Keys, Has.None.EndsWith("/Request.cs"));
        }
    }
}
