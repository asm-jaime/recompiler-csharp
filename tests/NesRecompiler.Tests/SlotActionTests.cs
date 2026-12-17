using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string SlotName = "Action_000E0_80E0";
    private const string SlotPath = "Rules/" + SlotName + "/SlotAction.cs";
    private delegate (bool Second, byte State, byte X, byte Y)? StartAction(bool requested, byte first,
        byte second, byte x, byte y);

    private NromCartridge SlotImage(string field = "FD03", string request = "A901", string extra = "",
        string port = "1540")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        image.Bytes[16 + 0x20E0] = 0x60;
        var main = Convert.FromHexString("A9EE8D00048D0604A9FE8DFB03A9018DFC03A9008D000320E080" +
            "A9018D000320E080A9018D000320E080" +
            $"{request}8D000320E080AD00038D0203A9EE8D0604{extra}20E080A9008D000320E080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        Convert.FromHexString("AD0003F040AD0004C9EED005A2064CFA80AD0604C9EED02DA20CA9079DFA03" +
            "ADFB031869059DFB03ADFC0338E9039DFC03" +
            $"A9009D{field}A9008D0003A9038D{port}A9048D010360").CopyTo(image.Bytes, 16 + 0xE0);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void slot_action_should_choose_a_free_slot_and_keep_a_busy_request_until_retried()
    {
        // Arrange
        var cartridge = SlotImage();
        var files = Trace(cartridge, 1);
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("SlotAction", [CSharpSyntaxTree.ParseText(files[SlotPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var expected = RunMovement(cartridge, original);
        var live = RunMovement(cartridge, CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{SlotName}.SlotAction", true)!;
        var start = type.GetMethod("Start")!.CreateDelegate<StartAction>(Activator.CreateInstance(type));
        Assert.That(start(false, 238, 238, 12, 45), Is.Null);
        Assert.That(start(true, 7, 7, 12, 45), Is.Null);
        Assert.That(start(true, 238, 238, 254, 1), Is.EqualTo((false, (byte)7, (byte)3, (byte)254)));
        Assert.That(start(true, 7, 238, 1, 8), Is.EqualTo((true, (byte)7, (byte)6, (byte)5)));
        Assert.That(live.Console.Peek(0x302), Is.EqualTo(1));
        Assert.That(live.Console.Peek(0x406), Is.EqualTo(7));
        Assert.That(live.Console.Peek(0x407), Is.EqualTo(3));
        Assert.That(live.Console.Peek(0x408), Is.EqualTo(254));
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 6)));
        Assert.That(files["Rules/README.txt"], Does.Contain("SlotAction.Start"));
        Assert.That(files["recovery.tsv"], Does.Contain("Hardware\tDevice access\t3"));
    }

    [Test]
    public void slot_action_should_require_a_complete_busy_path_and_keep_trace_counts_separate()
    {
        // Arrange
        var cartridge = SlotImage(request: "A9018D1640A9008D1640AD16402901");
        var compilation = new NesPipeline().CompileGame(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(program, 1, []);
        var primary = new ProjectSource().Write(compilation, cartridge, map);

        // Act
        map.RunMovementTrace(program, 1, new Dictionary<int, byte> { [1] = 1 });
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(primary.ContainsKey(SlotPath), Is.False);
        Assert.That(files.ContainsKey(SlotPath), Is.True);
        Assert.That(files["recovery.tsv"], Does.Contain("80F6\t000F6\t000F7\t\t1\tAdapter"));
        Assert.That(files["action-traces.tsv"], Does.Contain("1\t80F6\t000F6\t3\t000E0_80E0"));
    }

    [Test]
    public void slot_action_should_reject_overlapping_fields_and_unknown_device_writes()
    {
        // Arrange
        foreach (var cartridge in new[] { SlotImage("FB03"), SlotImage("F403"), SlotImage(port: "0040") })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("Dendy\t80E0\t"));
            Assert.That(files.ContainsKey(SlotPath), Is.False);
        }
    }

    [Test]
    public void slot_action_should_apply_an_edited_position_only_in_unhooked_execution()
    {
        // Arrange
        var cartridge = SlotImage();
        var files = Trace(cartridge, 1);
        files[SlotPath] = files[SlotPath].Replace("x + 5", "x + 12");
        var program = CompileGameSources(files);
        var hooked = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0xE0, (frame, pc, offset, ram, state) => { });

        // Act
        var live = RunMovement(cartridge, program);
        hooked.RunFrame(program);

        // Assert
        Assert.That(live.Console.Peek(0x401), Is.EqualTo(10));
        Assert.That(live.Console.Peek(0x407), Is.EqualTo(10));
        Assert.That(hooked.Peek(0x401), Is.EqualTo(3));
        Assert.That(hooked.Peek(0x407), Is.EqualTo(3));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 6)));
    }

    [Test]
    public void slot_action_should_keep_the_live_bank_and_instruction_boundaries()
    {
        // Arrange
        var cartridge = SlotImage(extra: "A9068D0080A9018D1640A9008D1640AD164029018D0180");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.PlayerOne = 1;
        console.Cpu.RuleCompleted += visits.Add;
        var cuts = new List<RuleVisit>();

        // Act
        console.RunFrame(program);
        foreach (var cycles in new[] { 42, 86, 111, 136, 163, 191, 215, 248, 279, 311, 396, 419, 452 })
        {
            var expected = RunMovement(cartridge, original, cycles);
            var live = RunMovement(cartridge, program, cycles);
            cuts.AddRange(live.Visits);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        }
        Assert.That(console.ProgramOffset(0x80E0), Is.EqualTo(0x20E0));
        Assert.That(console.Peek(0x406), Is.EqualTo(238));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 4)));
        Assert.That(cuts.Select(visit => visit.Execution), Does.Contain("Frame boundary"));
    }

    [Test]
    public void slot_action_should_yield_to_an_interrupt_between_indexed_writes()
    {
        // Arrange
        var cartridge = SlotImage(extra: "58");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var baseline = RunMovement(cartridge, original);
        var lastWrite = baseline.Bus.Last(access => access is { Address: 0x407, Kind: BusAccessKind.Write });
        var visits = new List<RuleVisit>();

        (List<BusAccess> Bus, CpuState State) Run(IRecompiledProgram game)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            var start = console.Cycles + 29829 - lastWrite.Cycle;
            while (console.Cycles < start)
            {
                console.Read(0);
            }
            console.Cpu.RuleCompleted += visits.Add;
            console.Cpu.BusAccessed += bus.Add;
            console.RunFrame(game);
            return (bus, console.Cpu.State);
        }

        // Act
        var expected = Run(original);
        var live = Run(program);

        // Assert
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.State, Is.EqualTo(expected.State));
        Assert.That(live.Bus.Any(access => access.Address == 0xE100), Is.True);
        Assert.That(visits.Select(visit => visit.Execution), Does.Contain("Interrupt"));
    }

    [Test]
    public void slot_action_should_follow_edited_priority_before_consuming_the_request()
    {
        // Arrange
        var cartridge = SlotImage();
        var files = Trace(cartridge, 1);
        files[SlotPath] = files[SlotPath].Replace("var useSecond = first != free;", "var useSecond = second == free;");
        var program = CompileGameSources(files);

        // Act
        var live = RunMovement(cartridge, program);
        var selected = live.Bus.Where(access => access is
            { Kind: BusAccessKind.Write, Address: 0x400 or 0x406, Value: 7 }).ToArray();
        var consumed = live.Bus.Where(access => access is
            { Kind: BusAccessKind.Write, Address: 0x300, Value: 0 }).Skip(1).Take(3).ToArray();

        // Assert
        Assert.That(selected.Select(access => access.Address), Is.EqualTo(new[] { 0x406, 0x400, 0x406 }));
        Assert.That(consumed, Has.Length.EqualTo(3));
        Assert.That(selected.Zip(consumed).All(pair => pair.First.Cycle < pair.Second.Cycle), Is.True);
        Assert.That(live.Console.Peek(0x302), Is.EqualTo(1));
    }
}
