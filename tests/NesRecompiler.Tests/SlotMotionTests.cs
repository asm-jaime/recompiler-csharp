using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string MotionName = "Motion_000E0_80E0";
    private const string MotionPath = "Rules/" + MotionName + "/SlotMotion.cs";
    private delegate (byte Counter, bool Moved) AdvanceSlots(byte counter,
        Span<(byte Y, byte Age, byte? State)> slots, ReadOnlySpan<byte> table);

    private NromCartridge MotionImage(string age = "FB03", string lookup = "FC81", string extra = "")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        image.Bytes[16 + 0x20E0] = 0x60;
        var main = Convert.FromHexString("A9FF8D01038D0504A9078DFF03A9028D00048D0104A9DD8D0404A9FC8D0604" +
            $"20E08020E08020E08020E080{extra}20E080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        Convert.FromHexString("EE0103AD0103C902902FA9008D0103A205BDFC0338E90718" +
            $"BC{age}79{lookup}9DFC03FE{age}BD{age}C903D005A9DD9DFA038A186905AAE00FD0D860")
            .CopyTo(image.Bytes, 16 + 0xE0);
        image.Bytes[16 + 0x1FE] = 1;
        image.Bytes[16 + 0x1FF] = 5;
        image.Bytes[16 + 0x2FB] = 12;
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void slot_motion_should_wrap_the_counter_move_free_slots_and_release_only_at_the_limit()
    {
        // Arrange
        var cartridge = MotionImage();
        var files = Trace(cartridge, 1);
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        (byte Y, byte Age, byte? State)[] slots = [(2, 2, 7), (252, 255, 221)];
        var table = new byte[256];
        table[2] = 1;
        table[255] = 12;

        // Act
        var compilation = CSharpCompilation.Create("SlotMotion", [CSharpSyntaxTree.ParseText(files[MotionPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var expected = RunMovement(cartridge, original);
        var live = RunMovement(cartridge, CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{MotionName}.SlotMotion", true)!;
        var advance = type.GetMethod("Advance")!.CreateDelegate<AdvanceSlots>(Activator.CreateInstance(type));
        Assert.That(advance(255, slots, table), Is.EqualTo(((byte)0, false)));
        Assert.That(advance(0, slots, table), Is.EqualTo(((byte)1, false)));
        Assert.That(advance(1, slots, table), Is.EqualTo(((byte)0, true)));
        Assert.That(slots[0], Is.EqualTo(((byte)252, (byte)3, (byte?)221)));
        Assert.That(slots[1], Is.EqualTo(((byte)1, (byte)0, (byte?)null)));
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Console.Peek(0x3FF), Is.EqualTo(221));
        Assert.That(live.Console.Peek(0x401), Is.EqualTo(250));
        Assert.That(live.Console.Peek(0x406), Is.EqualTo(252));
        Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 5)));
        Assert.That(files["Rules/README.txt"], Does.Contain("SlotMotion.Advance"));
    }

    [Test]
    public void slot_motion_should_use_edited_table_bytes_and_keep_timed_page_crossings()
    {
        // Arrange
        var cartridge = MotionImage();
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));

        (List<BusAccess> Bus, DendyConsole Console) Run(IRecompiledProgram game)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            console.DefineTable(0x2FB, [20]);
            console.Cpu.BusAccessed += bus.Add;
            console.RunFrame(game);
            return (bus, console);
        }

        // Act
        var expected = Run(original);
        var live = Run(program);

        // Assert
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Console.Peek(0x406), Is.EqualTo(4));
        Assert.That(live.Bus.Any(access => access is { Address: 0x82FB, Value: 20 }), Is.True);
    }

    [Test]
    public void slot_motion_should_reject_aliases_and_tables_across_bank_boundaries()
    {
        // Arrange
        foreach (var cartridge in new[] { MotionImage("FC03"), MotionImage(lookup: "FC9F") })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("Dendy\t80E0\t"));
            Assert.That(files.ContainsKey(MotionPath), Is.False);
        }
    }

    [Test]
    public void slot_motion_should_preserve_timed_hooks_and_use_edited_height_and_duration()
    {
        // Arrange
        var cartridge = MotionImage();
        var files = Trace(cartridge, 1);
        files[MotionPath] = files[MotionPath].Replace("slot.Y - 7", "slot.Y - 5")
            .Replace("slot.Age == 3", "slot.Age == 9");
        var program = CompileGameSources(files);
        var hooked = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0xE0, (frame, pc, offset, ram, state) => { });

        // Act
        var live = RunMovement(cartridge, program);
        hooked.RunFrame(program);

        // Assert
        Assert.That(live.Console.Peek(0x401), Is.EqualTo(254));
        Assert.That(live.Console.Peek(0x3FF), Is.EqualTo(7));
        Assert.That(hooked.Peek(0x401), Is.EqualTo(250));
        Assert.That(hooked.Peek(0x3FF), Is.EqualTo(221));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 5)));
    }

    [Test]
    public void slot_motion_should_resume_each_phase_of_the_loop_and_check_the_live_bank()
    {
        // Arrange
        var cartridge = MotionImage(extra: "A9068D0080A9018D1640A9008D1640AD164029018D0180");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.PlayerOne = 1;
        console.Cpu.RuleCompleted += visits.Add;
        var cuts = new List<RuleVisit>();

        // Act
        console.RunFrame(program);
        foreach (var cycles in new[] { 52, 80, 110, 124, 130, 141, 149, 165, 179, 184, 199, 212, 237, 258, 289 })
        {
            var expected = RunMovement(cartridge, original, cycles);
            var live = RunMovement(cartridge, program, cycles);
            cuts.AddRange(live.Visits);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        }
        Assert.That(console.ProgramOffset(0x80E0), Is.EqualTo(0x20E0));
        Assert.That(console.Peek(0x401), Is.EqualTo(252));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 4)));
        Assert.That(cuts.Select(visit => visit.Execution), Does.Contain("Frame boundary"));
    }

    [Test]
    public void slot_motion_should_yield_to_an_interrupt_between_position_and_age()
    {
        // Arrange
        var cartridge = MotionImage(extra: "58");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var baseline = RunMovement(cartridge, original);
        var lastWrite = baseline.Bus.Last(access => access is { Address: 0x401, Kind: BusAccessKind.Write });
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
    public void slot_motion_should_read_the_current_data_bank_after_a_mapper_write()
    {
        // Arrange
        var cartridge = MotionImage(lookup: "FCA1", extra: "A9078D0080A9008D0180");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));

        // Act
        var expected = RunMovement(cartridge, original);
        var live = RunMovement(cartridge, program);

        // Assert
        Assert.That(live.Console.ProgramOffset(0xA1FF), Is.EqualTo(0x1FF));
        Assert.That(live.Console.Peek(0x401), Is.EqualTo(251));
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 5)));
    }
}
