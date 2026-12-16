using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private NromCartridge TransitionCartridge()
    {
        var image = new NromImage();
        Convert.FromHexString("A9038520A901AABDFF81C620D0F885214C1080").CopyTo(image.Bytes, 16);
        Convert.FromHexString("0002030401").CopyTo(image.Bytes, 16 + 0x1FF);
        Convert.FromHexString("008000800080").CopyTo(image.Bytes, 16 + 0x3FFA);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void transition_loop_should_resume_at_each_frame_cut_and_use_the_installed_table()
    {
        // Arrange
        var cartridge = TransitionCartridge();
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var generated = CompileGameSources(Trace(cartridge, 1));
        var visits = new List<RuleVisit>();
        (CpuState State, byte Result, List<BusAccess> Bus) Run(IRecompiledProgram program, int cycles)
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.DefineTable(0x1FF, [0, 3, 2, 4, 1]);
            while (console.Cycles < DendyConsole.FirstFrameCycles - cycles)
            {
                console.Read(0);
            }
            var bus = new List<BusAccess>();
            console.Cpu.BusAccessed += bus.Add;
            console.Cpu.RuleCompleted += visits.Add;
            console.RunFrame(program);
            console.RunFrame(program);
            return (console.Cpu.State, console.Peek(0x21), bus);
        }

        foreach (var cycles in new[] { 9, 14, 19, 22 })
        {
            // Act
            visits.Clear();
            var expected = Run(baseline, cycles);
            var actual = Run(generated, cycles);

            // Assert
            Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            Assert.That(actual.State, Is.EqualTo(expected.State));
            Assert.That(actual.Result, Is.EqualTo(1));
            Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Frame boundary", "Called" }));
        }
    }

    [Test]
    public void transition_loop_should_walk_the_table_in_isolation_and_apply_edited_steps_in_live_play()
    {
        // Arrange
        var cartridge = TransitionCartridge();
        var files = Trace(cartridge, 1);
        const string name = "Transition_00006_8006";
        const string path = "Rules/" + name + "/Transition.cs";
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        (DendyConsole Console, List<BusAccess> Bus, List<RuleVisit> Visits) Run(IRecompiledProgram program)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.BusAccessed += bus.Add;
            console.Cpu.RuleCompleted += visits.Add;
            console.RunFrame(program);
            return (console, bus, visits);
        }

        // Act
        var source = files[path];
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Transition", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var timed = Run(baseline);
        var original = Run(CompileGameSources(files));
        files["Rules/" + name + "/Edit.cs"] = """
            namespace Recovered.Transition_00006_8006;

            public sealed partial class Transition
            {
                partial void Adjust(byte current, ref byte next)
                {
                    if (current == 2)
                    {
                        next = 4;
                    }
                }
            }
            """;
        var edited = Run(CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{name}.Transition", true)!;
        var steps = type.GetMethod("Steps")!.CreateDelegate<Func<byte, byte, ReadOnlyMemory<byte>, IEnumerable<byte>>>(
            Activator.CreateInstance(type));
        byte[] table = [0, 2, 3, 4, 1];
        Assert.That(steps(1, 3, table), Is.EqualTo(new[] { 2, 3, 4 }));
        Assert.That(steps(1, 0, table).ToArray(), Has.Length.EqualTo(256));
        Assert.That(original.Bus, Is.EqualTo(timed.Bus));
        Assert.That(original.Console.Cpu.State, Is.EqualTo(timed.Console.Cpu.State));
        Assert.That(original.Visits, Does.Contain(new RuleVisit(0x8006, 6, name + ".Transition.Steps", "Called")));
        Assert.That(original.Console.Peek(0x21), Is.EqualTo(4));
        Assert.That(edited.Console.Peek(0x21), Is.EqualTo(1));
        Assert.That(edited.Console.Cpu.State.X, Is.EqualTo(4));
        Assert.That(edited.Console.Peek(0x20), Is.Zero);
        Assert.That(files["decisions.tsv"], Does.Contain("Transition_00006_8006\tLookup\t8007"));
    }
}
