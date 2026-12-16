using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void spend_should_apply_a_zero_floor_and_preserve_saved_value_flags_and_timed_exits()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A9018520A540852138E520B002A9008540084C1280"));
        var files = Trace(cartridge, 1);
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var generated = CompileGameSources(files);
        files["Rules/Spend_00004_8004/Edit.cs"] = """
            namespace Recovered.Spend_00004_8004;

            public sealed partial class Spend
            {
                partial void Adjust(byte value, byte cost, ref byte remaining)
                {
                    if (value == 100)
                    {
                        remaining = 90;
                    }
                }
            }
            """;

        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
            IRecompiledProgram program, byte value, int cut)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x40, value);
            while (console.Cycles < DendyConsole.FirstFrameCycles - cut)
            {
                console.Read(0);
            }
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.BusAccessed += bus.Add;
            console.Cpu.RuleCompleted += visits.Add;
            console.RunFrame(program);
            console.RunFrame(program);
            return (console, bus, visits);
        }

        // Act
        var source = files["Rules/Spend_00004_8004/Spend.cs"];
        var edited = CompileGameSources(files);
        var changed = Run(edited, 100, 30);

        // Assert
        Assert.That(source, Does.Contain("value - cost").And.Not.Contain("NesRecompiler"));
        Assert.That(files["Rules/README.txt"], Does.Contain("Rules/Spend_00004_8004/Spend.cs"));
        Assert.That(changed.Console.Peek(0x40), Is.EqualTo(90));
        Assert.That(changed.Console.Peek(0x21), Is.EqualTo(100));
        Assert.That(changed.Visits, Does.Contain(new RuleVisit(0x8004, 4, "Spend_00004_8004.Spend.Remaining", "Called")));
        Assert.That(Run(edited, 0, 30).Console.Peek(0x40), Is.Zero);
        Assert.That(Run(edited, 5, 30).Console.Peek(0x40), Is.EqualTo(4));
        foreach (byte value in new byte[] { 0, 1, 2, 128, 255 })
        {
            foreach (var cut in new[] { 8, 11, 13, 16, 18, 19, 20, 23, 30 })
            {
                var expected = Run(timed, value, cut);
                var actual = Run(generated, value, cut);
                Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            }
        }
    }

    [Test]
    public void spend_should_recognize_the_decoded_floor_even_when_discovery_did_not_underflow()
    {
        // Arrange
        var fixture = new InstructionFixture();
        var cartridge = fixture.Cartridge(Convert.FromHexString("A9058540A540852138E520B002A90085404C1180"));
        var nonzero = fixture.Cartridge(Convert.FromHexString("A9058540A540852138E520B002A90185404C1180"));

        // Act
        var files = Trace(cartridge, 1);
        var other = Trace(nonzero, 1);

        // Assert
        Assert.That(files.Keys, Does.Contain("Rules/Spend_00004_8004/Spend.cs"));
        Assert.That(other.Keys, Has.None.EndsWith("/Spend.cs"));
    }

    [Test]
    public void word_sum_guide_should_list_the_standalone_source_and_timing_limits()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString("A5401865508540A541655185414C0D80"));

        // Act
        var guide = Trace(cartridge, 1)["Rules/README.txt"];

        // Assert
        Assert.That(guide, Does.Contain("Rules/WordSum_00000_8000/WordSum.cs").And.Contain("WordSumAdapter.cs"));
    }
}
