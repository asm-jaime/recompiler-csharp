using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void word_sum_should_apply_a_live_edit_across_bytes_and_preserve_timed_resume_at_each_boundary()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString("A5401865508540A54165518541084C0E80"));
        var files = Trace(cartridge, 1);
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var generated = CompileGameSources(files);
        files["Rules/WordSum_00000_8000/Edit.cs"] = """
            namespace Recovered.WordSum_00000_8000;

            public sealed partial class WordSum
            {
                partial void Adjust(ushort value, ushort amount, ref int result)
                {
                    result += 3;
                }
            }
            """;

        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
            IRecompiledProgram program, int value, int amount, int cut)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x40, (byte)value);
            console.Write(0x41, (byte)(value >> 8));
            console.Write(0x50, (byte)amount);
            console.Write(0x51, (byte)(amount >> 8));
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
        var source = files["Rules/WordSum_00000_8000/WordSum.cs"];
        var changed = Run(CompileGameSources(files), 0x12FE, 0x0101, 24);

        // Assert
        Assert.That(source, Does.Contain("value + amount").And.Not.Contain("NesRecompiler"));
        Assert.That(changed.Console.Peek(0x40), Is.EqualTo(2));
        Assert.That(changed.Console.Peek(0x41), Is.EqualTo(0x14));
        Assert.That(changed.Console.Peek(0x50), Is.EqualTo(1));
        Assert.That(changed.Visits, Does.Contain(new RuleVisit(0x8000, 0, "WordSum_00000_8000.WordSum.Add", "Called")));
        foreach (var (value, amount) in new[] { (0, 0), (0xFF, 1), (0x7FFF, 1), (0xFF01, 0xFFFE), (0x8000, 0x8000) })
        {
            foreach (var cut in new[] { 3, 5, 8, 11, 14, 17, 20 })
            {
                var expected = Run(timed, value, amount, cut);
                var actual = Run(generated, value, amount, cut);
                Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            }
        }
    }

    [Test]
    public void word_sum_should_use_the_live_high_operand_if_it_changes_after_the_low_store()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString("A5401865508540A541655185414C0D80"));
        var program = CompileGameSources(Trace(cartridge, 1));
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x40, 255);
        console.Write(0x50, 1);
        var visits = new List<RuleVisit>();
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Kind: BusAccessKind.Write, Address: 0x40 })
            {
                console.Write(0x51, 3);
            }
        };

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(0x40), Is.Zero);
        Assert.That(console.Peek(0x41), Is.EqualTo(4));
        Assert.That(visits, Does.Contain(new RuleVisit(0x8000, 0, "WordSum_00000_8000.WordSum.Add", "Changed high byte")));
    }

    [Test]
    public void word_sum_should_leave_aliasing_or_nonconsecutive_high_bytes_on_the_timed_path()
    {
        // Arrange
        var fixture = new InstructionFixture();
        foreach (var program in new[] { "A54018653F8540A541654085414C0D80", "A5401865508540A542655185424C0D80" })
        {
            var cartridge = fixture.Cartridge(Convert.FromHexString(program));

            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files.Keys, Has.None.EndsWith("/WordSum.cs"));
        }
    }
}
