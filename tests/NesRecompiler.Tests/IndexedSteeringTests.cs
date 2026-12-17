using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string SteeringName = "Steering_000F5_80F5";
    private const string SteeringPath = "Rules/" + SteeringName + "/Steering.cs";
    private const string SteeringRule = SteeringName + ".Steering.Turn";

    private NromCartridge SteeringImage(string left = "04", string right = "02", string mask = "1F",
        string carry = "38", string store = "FF04", string target = "1881", string training = "02")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        Convert.FromHexString($"58A20320F580A510D010A9048D010320F580A9{training}8D010320F5804C1AE0")
            .CopyTo(image.Bytes, 16 + 0x6000);
        var routine = $"BDFE0229{left}F00CBDFF04{carry}E9019D{store}4C{target}" +
            $"BDFE0229{right}F009BDFF041869019DFF04BDFF0429{mask}9DFF0460";
        Convert.FromHexString(routine).CopyTo(image.Bytes, 16 + 0xF5);
        Convert.FromHexString(routine.Replace("6901", "6903")).CopyTo(image.Bytes, 16 + 0x20F5);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void indexed_steering_should_generate_an_independent_rule_and_map_both_paths()
    {
        // Arrange
        var files = Trace(SteeringImage(), 1);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("IndependentSteering", [CSharpSyntaxTree.ParseText(files[SteeringPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{SteeringName}.Steering", true)!;
        var instance = Activator.CreateInstance(type);
        var turn = type.GetMethod("Turn")!.CreateDelegate<Func<byte, int, (byte Intermediate, byte Heading)>>(instance);
        var direction = type.GetMethod("Direction")!.CreateDelegate<Func<byte, int>>(instance);
        for (var buttons = 0; buttons < 256; buttons++)
        {
            var step = (buttons & 6) switch { 0 => 0, 2 => 1, _ => -1 };
            for (var heading = 0; heading < 256; heading++)
            {
                var next = turn((byte)heading, direction((byte)buttons));
                if (next.Intermediate != ((heading + step) & 255) || next.Heading != ((heading + step) & 31))
                {
                    Assert.Fail($"Unexpected heading at {heading} with buttons {buttons}");
                }
            }
        }
        Assert.That(files["Rules/README.txt"], Does.Contain(SteeringPath));
        Assert.That(files["decisions.tsv"], Does.Contain($"{SteeringName}\tExit\t8120\t00120"));
        Assert.That(files["recovery.tsv"], Does.Contain($"\tRule\t{SteeringRule}"));
        Assert.That(files["recovery.tsv"].Split('\n').Count(line => line.Contains($"\tAdapter\t{SteeringRule}")), Is.EqualTo(17));
        Assert.That(((IRuleMap)CompileGameSources(files)).RuleLocations,
            Does.Contain(new RuleLocation(0x80F5, 0xF5, SteeringRule, SteeringPath)));
    }

    [Test]
    public void indexed_steering_should_reject_partial_traces_and_inconsistent_updates()
    {
        // Arrange
        foreach (var cartridge in new[]
        {
            SteeringImage(training: "04"), SteeringImage(carry: "18"), SteeringImage(mask: "1D"),
            SteeringImage(store: "FE04"), SteeringImage(target: "1B81"), SteeringImage(left: "0C"),
            SteeringImage(right: "06")
        })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("80F5\t000F5"));
            Assert.That(files.ContainsKey(SteeringPath), Is.False);
        }
    }

    private (List<BusAccess> Bus, List<RuleVisit> Visits, DendyConsole Console) RunSteering(
        NromCartridge cartridge, IRecompiledProgram game, byte buttons, byte heading, int delay = 0,
        Action<DendyConsole, BusAccess>? observe = null, bool hook = false, bool singleStep = false)
    {
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x10, 1);
        console.Write(0x301, buttons);
        console.Write(0x502, heading);
        var visits = new List<RuleVisit>();
        var bus = new List<BusAccess>();
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += access =>
        {
            bus.Add(access);
            observe?.Invoke(console, access);
        };
        if (hook)
        {
            console.AfterInstruction(0x100, (frame, pc, offset, ram, state) => { });
        }
        for (var i = 0; i < delay; i++)
        {
            console.Read(0);
        }
        if (singleStep)
        {
            for (var i = 0; i < 4; i++)
            {
                game.Step(console.Cpu);
            }
        }
        console.RunFrame(game);
        if (console.Cpu.ProgramCounter != 0xE01A)
        {
            console.RunFrame(game);
        }
        return (bus, visits, console);
    }

    [Test]
    public void indexed_steering_should_preserve_page_crossings_flags_priority_and_intermediate_writes()
    {
        // Arrange
        var cartridge = SteeringImage();
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(Trace(cartridge, 1));

        // Act
        foreach (byte buttons in new byte[] { 0, 2, 4, 6 })
        {
            foreach (byte heading in new byte[] { 0, 31, 127, 128, 255 })
            {
                var expected = RunSteering(cartridge, timed, buttons, heading);
                var live = RunSteering(cartridge, game, buttons, heading);

                // Assert
                Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True);
                Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                Assert.That(live.Visits, Is.EqualTo(new[] { new RuleVisit(0x80F5, 0xF5, SteeringRule, "Called") }));
                var writes = live.Bus.Where(access => access is { Address: 0x502, Kind: BusAccessKind.Write })
                    .Select(access => (int)access.Value);
                var next = heading + (buttons switch { 0 => 0, 2 => 1, _ => -1 });
                if (buttons == 0)
                {
                    Assert.That(writes, Is.EqualTo(new[] { next & 31 }));
                }
                else
                {
                    Assert.That(writes, Is.EqualTo(new[] { next & 255, next & 31 }));
                }
            }
        }
    }

    [Test]
    public void indexed_steering_should_use_live_memory_for_both_reloads()
    {
        // Arrange
        var cartridge = SteeringImage();
        var game = CompileGameSources(Trace(cartridge, 1));
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        void Observe(DendyConsole console, BusAccess access)
        {
            if (access is { Address: 0x301, Value: 0 })
            {
                console.Write(0x301, 6);
            }
            if (access is { Address: 0x502, Kind: BusAccessKind.Write, Value: 2 })
            {
                console.Write(0x502, 0x37);
            }
        }

        // Act
        var expected = RunSteering(cartridge, timed, 0, 1, observe: Observe);
        var live = RunSteering(cartridge, game, 0, 1, observe: Observe);

        // Assert
        Assert.That(live.Console.Peek(0x502), Is.EqualTo(0x17));
        Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True);
        Assert.That(live.Visits.Single().Execution, Is.EqualTo("Called"));
    }

    [Test]
    public void indexed_steering_should_resume_timed_code_when_the_bank_changes()
    {
        // Arrange
        var cartridge = SteeringImage();
        var game = CompileGameSources(Trace(cartridge, 1));

        // Act
        var live = RunSteering(cartridge, game, 2, 5, observe: (console, access) =>
        {
            if (access is { Address: 0x502, Kind: BusAccessKind.Read, Value: 5 })
            {
                console.Write(0x8000, 6);
                console.Write(0x8001, 1);
            }
        });

        // Assert
        Assert.That(live.Console.Peek(0x502), Is.EqualTo(8));
        Assert.That(live.Visits.Single().Execution, Is.EqualTo("Changed mapping"));
    }

    [Test]
    public void indexed_steering_should_apply_an_edit_only_to_live_unhooked_updates()
    {
        // Arrange
        var cartridge = SteeringImage();
        var files = Trace(cartridge, 1);
        files[SteeringPath] = files[SteeringPath].Replace("step = 1", "step = 2");
        var game = CompileGameSources(files);

        // Act
        var left = RunSteering(cartridge, game, 6, 0);
        var right = RunSteering(cartridge, game, 2, 31);
        var hooked = RunSteering(cartridge, game, 2, 31, hook: true);
        var stepped = RunSteering(cartridge, game, 2, 31, singleStep: true);

        // Assert
        Assert.That(left.Console.Peek(0x502), Is.EqualTo(30));
        Assert.That(right.Console.Peek(0x502), Is.EqualTo(1));
        Assert.That(hooked.Console.Peek(0x502), Is.Zero);
        Assert.That(hooked.Visits.Single().Execution, Is.EqualTo("Instruction hook"));
        Assert.That(stepped.Console.Peek(0x502), Is.Zero);
        Assert.That(stepped.Visits.Single().Execution, Is.EqualTo("Single step"));
    }

    [Test]
    public void indexed_steering_should_preserve_timing_at_frame_cuts_and_interrupts()
    {
        // Arrange
        var cartridge = SteeringImage();
        var game = CompileGameSources(Trace(cartridge, 1));
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var setup = DendyConsole.PowerOn(cartridge).Cycles + 3;
        foreach (byte buttons in new byte[] { 2, 4 })
        {
            var bus = RunSteering(cartridge, timed, buttons, 0).Bus;
            var start = bus.First(access => access.Address == 0x80F5).Cycle;
            var lastStore = bus.First(access => access.Address == 0x811D).Cycle;
            var read = bus.First(access => access.Address == 0x502).Cycle;

            // Act
            foreach (var cut in new[] { 1, 5, 7, 12, 16, 20, 24, 28, 32, 36 })
            {
                var delay = DendyConsole.FirstFrameCycles - (int)(setup + start - 1) - cut;
                var expected = RunSteering(cartridge, timed, buttons, 0, delay);
                var live = RunSteering(cartridge, game, buttons, 0, delay);

                // Assert
                Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True, $"Cut at {cut}");
                Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
                var execution = (cut <= lastStore - start) switch
                {
                    true => "Frame boundary",
                    false => "Called"
                };
                Assert.That(live.Visits.Single().Execution, Is.EqualTo(execution), $"Cut at {cut}");
            }
            var interruptDelay = 29829 - (int)read;
            var baseline = RunSteering(cartridge, timed, buttons, 0, interruptDelay);
            var interrupted = RunSteering(cartridge, game, buttons, 0, interruptDelay);
            Assert.That(interrupted.Bus.Any(access => access.Address == 0xE100), Is.True);
            Assert.That(interrupted.Bus.SequenceEqual(baseline.Bus), Is.True);
            Assert.That(interrupted.Console.Cpu.State, Is.EqualTo(baseline.Console.Cpu.State));
            Assert.That(interrupted.Visits.Single().Execution, Is.EqualTo("Interrupt"));
        }
    }
}
