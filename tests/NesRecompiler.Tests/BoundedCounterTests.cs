using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string BoundedName = "BoundedCounter_000F6_80F6";
    private const string BoundedPath = "Rules/" + BoundedName + "/BoundedCounter.cs";
    private const string BoundedRule = BoundedName + ".BoundedCounter.Increment";

    private NromCartridge BoundedImage(string field = "2202", string store = "2202",
        string add = "01", string branch = "B006", string carry = "18")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        Convert.FromHexString("5820F3804C04E0").CopyTo(image.Bytes, 16 + 0x6000);
        image.Bytes[16 + 0x120] = 0x60;
        Convert.FromHexString("C9C8B0061869028D2202086860").CopyTo(image.Bytes, 16 + 0x20F9);
        Convert.FromHexString($"202081AD{field}C9C8{branch}{carry}69{add}8D{store}086860")
            .CopyTo(image.Bytes, 16 + 0xF3);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void bounded_counter_should_generate_an_independent_rule_and_map_the_observed_continuation()
    {
        // Arrange
        var files = Trace(BoundedImage(), 1);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("Independent", [CSharpSyntaxTree.ParseText(files[BoundedPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{BoundedName}.BoundedCounter", true)!;
        var increment = type.GetMethod("Increment")!.CreateDelegate<Func<byte, byte, byte?>>(Activator.CreateInstance(type));
        for (var limit = 0; limit <= 255; limit++)
        {
            for (var count = 0; count <= 255; count++)
            {
                byte? expected = null;
                if (count < limit)
                {
                    expected = (byte)(count + 1);
                }
                if (increment((byte)count, (byte)limit) != expected)
                {
                    Assert.Fail($"Unexpected result at count {count} and limit {limit}");
                }
            }
        }
        Assert.That(files["Rules/README.txt"], Does.Contain(BoundedPath));
        Assert.That(files["decisions.tsv"], Does.Contain($"{BoundedName}\tPriorCall\t80F3\t000F3"));
        Assert.That(files["decisions.tsv"], Does.Contain($"{BoundedName}\tExit\t8103\t00103"));
        Assert.That(files["recovery.tsv"], Does.Contain($"\tRule\t{BoundedRule}"));
        Assert.That(files["recovery.tsv"].Split('\n').Count(line => line.Contains($"\tAdapter\t{BoundedRule}")), Is.EqualTo(5));
        Assert.That(files["branches.tsv"], Does.Contain("80FB\t000FB\t8103\tunobserved"));
        Assert.That(((IRuleMap)CompileGameSources(files)).RuleLocations,
            Does.Contain(new RuleLocation(0x80F6, 0xF6, BoundedRule, BoundedPath)));
    }

    [Test]
    public void bounded_counter_should_reject_other_stores_carry_inputs_steps_and_branch_targets()
    {
        // Arrange
        foreach (var cartridge in new[]
        {
            BoundedImage(store: "2302"), BoundedImage(add: "02"), BoundedImage(carry: "38"),
            BoundedImage(branch: "B005"), BoundedImage(field: "4001", store: "4001")
        })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("80F6\t000F6"));
            Assert.That(files.ContainsKey(BoundedPath), Is.False);
        }
    }

    private (List<BusAccess> Bus, List<RuleVisit> Visits, DendyConsole Console) RunBounded(
        NromCartridge cartridge, IRecompiledProgram game, byte count, int delay = 0, bool hook = false)
    {
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x222, count);
        var visits = new List<RuleVisit>();
        var bus = new List<BusAccess>();
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += bus.Add;
        if (hook)
        {
            console.AfterInstruction(0xFB, (frame, pc, offset, ram, state) => { });
        }
        for (var i = 0; i < delay; i++)
        {
            console.Read(0);
        }
        console.RunFrame(game);
        if (console.Cpu.ProgramCounter != 0xE004)
        {
            console.RunFrame(game);
        }
        return (bus, visits, console);
    }

    [Test]
    public void bounded_counter_should_preserve_bus_and_flags_across_page_crossing_and_frame_cuts()
    {
        // Arrange
        var cartridge = BoundedImage();
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(Trace(cartridge, 1));
        var firstRead = RunBounded(cartridge, timed, 0).Bus.First(access => access.Address == 0x80F6);
        var setupCycles = DendyConsole.PowerOn(cartridge).Cycles + 1;
        var beforeLoad = setupCycles + firstRead.Cycle - 1;

        // Act
        foreach (byte count in new byte[] { 0, 127, 199, 200, 201, 255 })
        {
            var expected = RunBounded(cartridge, timed, count);
            var live = RunBounded(cartridge, game, count);

            // Assert
            Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True);
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits, Is.EqualTo(new[] { new RuleVisit(0x80F6, 0xF6, BoundedRule, "Called") }));
            var writes = live.Bus.Where(access => access is { Address: 0x222, Kind: BusAccessKind.Write });
            if (count < 200)
            {
                Assert.That(writes.Single().Value, Is.EqualTo(count + 1));
            }
            else
            {
                Assert.That(writes, Is.Empty);
                Assert.That(live.Bus.Any(access => access.Address == 0x8003), Is.True);
            }
        }
        foreach (var cut in new[] { 1, 4, 6, 8, 10, 12 })
        {
            var delay = DendyConsole.FirstFrameCycles - (int)beforeLoad - cut;
            var expected = RunBounded(cartridge, timed, 127, delay);
            var live = RunBounded(cartridge, game, 127, delay);
            Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True, $"Cut at {cut}");
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits.Single().Execution, Is.EqualTo("Frame boundary"), $"Cut at {cut}");
        }
    }

    [Test]
    public void bounded_counter_should_yield_to_interrupts_and_resume_from_the_live_registers()
    {
        // Arrange
        var cartridge = BoundedImage();
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(Trace(cartridge, 1));
        var read = RunBounded(cartridge, timed, 127).Bus.Single(access => access.Address == 0x222 &&
            access.Kind == BusAccessKind.Read);
        var delay = 29829 - (int)read.Cycle;

        // Act
        var expected = RunBounded(cartridge, timed, 127, delay);
        var live = RunBounded(cartridge, game, 127, delay);

        // Assert
        Assert.That(live.Bus.Any(access => access.Address == 0xE100), Is.True);
        Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True);
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Visits.Single().Execution, Is.EqualTo("Interrupt"));
    }

    [Test]
    public void bounded_counter_should_apply_edited_results_only_on_unhooked_full_entries()
    {
        // Arrange
        var cartridge = BoundedImage();
        var files = Trace(cartridge, 1);
        files[BoundedPath] = files[BoundedPath].Replace("count + 1", "count + 2").Replace("count >= limit", "count >= 10");
        var edited = CompileGameSources(files);
        var step = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        step.Cpu.RuleCompleted += visits.Add;

        // Act
        var incremented = RunBounded(cartridge, edited, 2);
        var denied = RunBounded(cartridge, edited, 10);
        var hooked = RunBounded(cartridge, edited, 10, hook: true);
        for (var i = 0; i < 5; i++)
        {
            edited.Step(step.Cpu);
        }
        step.RunFrame(edited);

        // Assert
        Assert.That(incremented.Console.Peek(0x222), Is.EqualTo(4));
        Assert.That(denied.Console.Peek(0x222), Is.EqualTo(10));
        Assert.That(hooked.Console.Peek(0x222), Is.EqualTo(11));
        Assert.That(hooked.Visits.Single().Execution, Is.EqualTo("Instruction hook"));
        Assert.That(step.Peek(0x222), Is.EqualTo(1));
        Assert.That(visits.Single().Execution, Is.EqualTo("Single step"));
    }

    [Test]
    public void bounded_counter_should_leave_the_adapter_when_the_next_instruction_changes_banks()
    {
        // Arrange
        var cartridge = BoundedImage();
        var game = CompileGameSources(Trace(cartridge, 1));
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Address: 0x222, Kind: BusAccessKind.Read })
            {
                console.Write(0x8000, 6);
                console.Write(0x8001, 1);
            }
        };

        // Act
        console.RunFrame(game);

        // Assert
        Assert.That(console.ProgramOffset(0x80F9), Is.EqualTo(0x20F9));
        Assert.That(console.Peek(0x222), Is.EqualTo(2));
        Assert.That(visits.Single().Execution, Is.EqualTo("Changed mapping"));
    }
}
