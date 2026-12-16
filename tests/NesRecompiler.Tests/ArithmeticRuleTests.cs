using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void arithmetic_should_preserve_flags_and_bus_for_each_operation_and_apply_only_the_edited_rule()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(
            Convert.FromHexString("AD0004186D01048D020408AD000438ED01048D0304084C1680"));
        var files = Trace(cartridge, 1);
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var recovered = CompileGameSources(files);
        files["Rules/Sum_00000_8000/Edit.cs"] = """
            namespace Recovered.Sum_00000_8000;

            public sealed partial class Arithmetic
            {
                partial void Adjust(byte left, byte right, ref int result)
                {
                    result++;
                }
            }
            """;

        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(
            IRecompiledProgram program, byte left, byte right, int untilBoundary)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x400, left);
            console.Write(0x401, right);
            while (console.Cycles < DendyConsole.FirstFrameCycles - untilBoundary)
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
        var sum = files["Rules/Sum_00000_8000/Arithmetic.cs"];
        var difference = files["Rules/Difference_0000B_800B/Arithmetic.cs"];
        var edited = CompileGameSources(files);
        var changed = Run(edited, 11, 5, 45);
        var original = Run(recovered, 11, 5, 45);

        // Assert
        Assert.That(sum, Does.Contain("left + right").And.Not.Contain("NesRecompiler"));
        Assert.That(difference, Does.Contain("left - right").And.Not.Contain("NesRecompiler"));
        Assert.That(original.Console.Peek(0x402), Is.EqualTo(16));
        Assert.That(changed.Console.Peek(0x402), Is.EqualTo(17));
        Assert.That(changed.Console.Peek(0x403), Is.EqualTo(6));
        Assert.That(changed.Visits, Does.Contain(new RuleVisit(0x8000, 0, "Sum_00000_8000.Arithmetic.Add", "Called")));
        Assert.That(changed.Visits, Does.Contain(new RuleVisit(0x800B, 11, "Difference_0000B_800B.Arithmetic.Subtract", "Called")));
        foreach (var (left, right) in new (byte, byte)[] { (0, 0), (0, 1), (127, 1), (128, 1), (255, 1), (255, 255) })
        {
            foreach (var cycles in new[] { 4, 6, 10, 14, 21, 23, 27, 40 })
            {
                var timed = Run(baseline, left, right, cycles);
                var actual = Run(recovered, left, right, cycles);
                Assert.That(actual.Console.Cpu.State, Is.EqualTo(timed.Console.Cpu.State));
                Assert.That(actual.Bus, Is.EqualTo(timed.Bus));
            }
        }
    }
}
