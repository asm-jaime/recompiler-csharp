using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string MovementName = "Movement_00080_8080";
    private const string MovementPath = "Rules/" + MovementName + "/Movement.cs";
    private delegate byte? Move(byte position, Span<byte> objects);

    private NromCartridge MovementImage(bool increasing, string controller = "", string request = "6002")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        image.Bytes[16 + 0x2080] = 0x60;
        var (position, branch, move, shift) = increasing switch
        {
            true => ("06", "B0", "EE", "DE"),
            false => ("07", "90", "CE", "FE")
        };
        var main = Convert.FromHexString($"A9008D6002208080A9{position}8DFC02A9FF8D0003A9008D0403A9018D6002" +
            $"208080{controller}208080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        Convert.FromHexString($"AD{request}F01BADFC02C907{branch}06{move}FC024CA080A204{shift}FC028A186904AAE00CD0F460")
            .CopyTo(image.Bytes, 16 + 0x80);
        return NromCartridge.FromINes(image.Bytes);
    }

    private (List<BusAccess> Bus, List<RuleVisit> Visits, DendyConsole Console) RunMovement(
        NromCartridge cartridge, IRecompiledProgram program, int remainingCycles = 0)
    {
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        var bus = new List<BusAccess>();
        if (remainingCycles != 0)
        {
            while (console.Cycles < DendyConsole.FirstFrameCycles - remainingCycles)
            {
                console.Read(0);
            }
        }
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += bus.Add;
        console.RunFrame(program);
        if (remainingCycles != 0)
        {
            console.RunFrame(program);
        }
        return (bus, visits, console);
    }

    [Test]
    public void movement_routine_should_move_or_shift_wrapping_objects_in_standalone_and_live_calls()
    {
        // Arrange
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        foreach (var increasing in new[] { false, true })
        {
            var cartridge = MovementImage(increasing);
            var files = Trace(cartridge, 1);
            var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

            // Act
            var compilation = CSharpCompilation.Create("Movement", [CSharpSyntaxTree.ParseText(files[MovementPath])],
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            var expected = RunMovement(cartridge, original);
            var live = RunMovement(cartridge, CompileGameSources(files));

            // Assert
            Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
            var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{MovementName}.Movement", true)!;
            var move = type.GetMethod("Move")!.CreateDelegate<Move>(Activator.CreateInstance(type));
            var shifted = increasing switch
            {
                true => new byte[] { 254, 255 },
                false => new byte[] { 0, 1 }
            };
            for (var position = 0; position < 256; position++)
            {
                byte[] objects = [255, 0];
                var next = move((byte)position, objects);
                if (increasing == (position < 7))
                {
                    Assert.That(next, Is.EqualTo(position + (increasing switch { true => 1, false => -1 })));
                    Assert.That(objects, Is.EqualTo(new byte[] { 255, 0 }));
                }
                else
                {
                    Assert.That(next, Is.Null);
                    Assert.That(objects, Is.EqualTo(shifted));
                }
            }
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Inactive input", "Called", "Called" }));
            Assert.That(live.Console.Peek(0x300), Is.EqualTo(shifted[0]));
            Assert.That(live.Console.Peek(0x304), Is.EqualTo(shifted[1]));
        }
    }

    [Test]
    public void movement_routine_should_resume_timed_execution_at_frame_cuts()
    {
        // Arrange
        var cartridge = MovementImage(false);
        var files = Trace(cartridge, 1);
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(files);
        var visits = new List<RuleVisit>();

        // Act
        foreach (var cycles in new[] { 17, 65, 78, 116, 130, 147 })
        {
            var expected = RunMovement(cartridge, original, cycles);
            var live = RunMovement(cartridge, program, cycles);
            visits.AddRange(live.Visits);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        }
        Assert.That(visits.Select(visit => visit.Execution), Does.Contain("Frame boundary"));
    }

    [Test]
    public void movement_routine_should_require_the_edge_and_keep_other_boot_counts_separate()
    {
        // Arrange
        var cartridge = MovementImage(true, "A9018D1640A9008D1640AD164029018D6002");
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        var program = new SourceCompiler().Compile(compilation.Source);
        map.Run(program, 1, []);
        var primary = new ProjectSource().Write(compilation, cartridge, map);

        // Act
        map.RunMovementTrace(program, 1, new Dictionary<int, byte> { [1] = 1 });
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var game = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        console.PlayerOne = 1;
        console.RunFrame(game);

        // Assert
        Assert.That(primary.ContainsKey(MovementPath), Is.False);
        Assert.That(files.ContainsKey(MovementPath), Is.True);
        Assert.That(files["movement-traces.tsv"], Does.Contain("1\t8094\t00094\t2"));
        Assert.That(files["recovery.tsv"], Does.Not.Contain("Dendy\t8094\t"));
        Assert.That(files["decisions.tsv"], Does.Contain("8094\t00094"));
        Assert.That(console.Peek(0x304), Is.EqualTo(255));
    }

    [Test]
    public void movement_routine_should_reject_an_input_aliasing_a_shifted_object()
    {
        // Arrange
        var cartridge = MovementImage(false, request: "0003");

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["recovery.tsv"], Does.Contain("Dendy\t8094\t"));
        Assert.That(files.ContainsKey(MovementPath), Is.False);
    }

    [Test]
    public void movement_routine_should_apply_an_edit_and_fall_back_with_an_instruction_hook()
    {
        // Arrange
        var cartridge = MovementImage(false);
        var files = Trace(cartridge, 1);
        files["Change.cs"] = """
            namespace Recovered.Movement_00080_8080;

            public sealed partial class Movement
            {
                partial void AdjustStep(byte position, ref byte next)
                {
                    next = (byte)(position - 2);
                }
            }
            """;
        var program = CompileGameSources(files);
        var hooked = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0x8C, (frame, pc, offset, ram, state) => { });

        // Act
        var live = RunMovement(cartridge, program);
        hooked.RunFrame(program);

        // Assert
        Assert.That(live.Console.Peek(0x2FC), Is.EqualTo(5));
        Assert.That(hooked.Peek(0x2FC), Is.EqualTo(6));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 3)));
    }

    [Test]
    public void movement_routine_should_use_the_live_bank_after_a_linked_call()
    {
        // Arrange
        var cartridge = MovementImage(false, "A9068D0080A9018D1640A9008D1640AD164029018D0180");
        var files = Trace(cartridge, 1);
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.PlayerOne = 1;
        console.Cpu.RuleCompleted += visits.Add;

        // Act
        console.RunFrame(CompileGameSources(files));

        // Assert
        Assert.That(console.ProgramOffset(0x8080), Is.EqualTo(0x2080));
        Assert.That(console.Peek(0x300), Is.EqualTo(255));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Inactive input", "Called" }));
    }

    [Test]
    public void movement_routine_should_point_readers_to_the_live_adapter_and_each_caller()
    {
        // Arrange
        var cartridge = MovementImage(true);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        var guide = files["Rules/README.txt"];
        Assert.That(guide, Does.Contain($"Game calls Movement.Move through Recompiled/{MovementName}/MovementAdapter.cs"));
        var callers = files["decisions.tsv"].Split(Environment.NewLine).Where(line => line.Contains("\tCaller\t")).ToArray();
        Assert.That(callers.Length, Is.EqualTo(3));
        foreach (var caller in callers)
        {
            Assert.That(guide, Does.Contain(caller.Split('\t')[6]));
        }
    }
}
