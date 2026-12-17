using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void feedback_caller_in_two_slots_should_link_once_and_report_both_cpu_addresses()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        var mapSecondSlotToPageZero = Convert.FromHexString("A9078D0080A9008D0180");
        mapSecondSlotToPageZero.CopyTo(image.Bytes, 16 + 0x6000);
        Convert.FromHexString("A98085202000802000A04C14E0").CopyTo(image.Bytes, 16 + 0x6000 + mapSecondSlotToPageZero.Length);
        Convert.FromHexString("2020E060").CopyTo(image.Bytes, 16);
        Convert.FromHexString("A5200A90024923852060").CopyTo(image.Bytes, 16 + 0x6020);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.Cpu.RuleCompleted += visits.Add;

        // Act
        var files = Trace(cartridge, 1);
        console.RunFrame(CompileGameSources(files));

        // Assert
        Assert.That(console.ProgramOffset(0x8000), Is.Zero);
        Assert.That(console.ProgramOffset(0xA000), Is.Zero);
        Assert.That(console.Peek(0x20), Is.EqualTo(0x46));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Called", "Called" }));
        Assert.That(files["decisions.tsv"], Does.Contain("Caller\t8000\t00000").And.Contain("Caller\tA000\t00000"));
    }

    [Test]
    public void feedback_subroutine_should_run_without_a_console_and_drive_both_live_paths()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 81 85 27 20 15 80 85 30 a9 21 85 27 20 15 80 85 31 4c 12 80
            a5 27 0a 90 02 49 1d 85 27 60
            """);
        var files = Trace(cartridge, 1);
        const string name = "Feedback_00015_8015";
        const string path = "Rules/" + name + "/Feedback.cs";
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
        var compilation = CSharpCompilation.Create("Feedback", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var original = Run(baseline);
        var live = Run(CompileGameSources(files));
        files[path] = source.Replace("0x1D", "0x39");
        var changed = Run(CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{name}.Feedback", true)!;
        var advance = type.GetMethod("Advance")!.CreateDelegate<Func<byte, byte>>(Activator.CreateInstance(type));
        for (var input = 0; input < 256; input++)
        {
            var expected = (input << 1) & 255;
            if (input >= 128)
            {
                expected ^= 0x1D;
            }
            Assert.That(advance((byte)input), Is.EqualTo(expected));
        }
        Assert.That(live.Bus, Is.EqualTo(original.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(original.Console.Cpu.State));
        Assert.That(live.Visits, Is.EqualTo(Enumerable.Repeat(new RuleVisit(0x8015, 21, name + ".Feedback.Advance", "Called"), 2)));
        Assert.That(live.Console.Peek(0x30), Is.EqualTo(0x1F));
        Assert.That(changed.Console.Peek(0x30), Is.EqualTo(0x3B));
        Assert.That(changed.Console.Peek(0x31), Is.EqualTo(0x42));
        Assert.That(files["decisions.tsv"], Does.Contain("Caller\t8004").And.Contain("Caller\t800D"));
    }

    [Test]
    public void feedback_calls_should_preserve_the_mapped_bank_and_report_hooks_that_require_single_steps()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("A9068D0080A9808520200080200080A9018D0180A98085202000802000804C1EE0")
            .CopyTo(image.Bytes, 16 + 0x6000);
        Convert.FromHexString("A5200A90024923852060").CopyTo(image.Bytes, 16);
        Convert.FromHexString("A5200A90024915852060").CopyTo(image.Bytes, 16 + 0x2000);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var files = Trace(cartridge, 1);
        var program = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.Cpu.RuleCompleted += visits.Add;
        var hooked = DendyConsole.PowerOn(cartridge);
        var writes = new List<byte>();
        hooked.AfterInstruction(0x2007, (frame, pc, offset, ram, state) => writes.Add(ram[0x20]));
        var fallbacks = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += fallbacks.Add;

        // Act
        console.RunFrame(program);
        hooked.RunFrame(program);

        // Assert
        Assert.That(visits.Select(visit => (visit.Pc, visit.Offset, visit.Execution)), Is.EqualTo(new (ushort, int, string)[]
        {
            (0x8000, 0, "Called"), (0x8000, 0, "Called"),
            (0x8000, 8192, "Called"), (0x8000, 8192, "Called")
        }));
        Assert.That(writes, Is.EqualTo(new[] { 0x15, 0x2A }));
        Assert.That(console.Peek(0x20), Is.EqualTo(0x2A));
        Assert.That(hooked.Cpu.State, Is.EqualTo(console.Cpu.State));
        Assert.That(fallbacks.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 4)));
    }

    [Test]
    public void feedback_should_stop_at_the_frame_boundary_and_resume_with_live_flags()
    {
        // Arrange
        var cartridge = Cartridge("a9 81 85 21 20 0a 80 4c 04 80 a5 21 0a 90 02 49 1d 85 21 60");
        var files = Trace(cartridge, 1);
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(files);
        var visits = new List<RuleVisit>();
        List<BusAccess> Run(IRecompiledProgram game)
        {
            var console = DendyConsole.PowerOn(cartridge);
            while (console.Cycles < DendyConsole.FirstFrameCycles - 16)
            {
                console.Read(0);
            }
            var accesses = new List<BusAccess>();
            console.Cpu.BusAccessed += accesses.Add;
            console.Cpu.RuleCompleted += visits.Add;
            console.RunFrame(game);
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x800D));
            console.RunFrame(game);
            return accesses;
        }

        // Act
        var expected = Run(baseline);
        var actual = Run(program);

        // Assert
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(visits.First().Execution, Is.EqualTo("Frame boundary"));
        Assert.That(visits[1].Execution, Is.EqualTo("Called"));
    }
}
