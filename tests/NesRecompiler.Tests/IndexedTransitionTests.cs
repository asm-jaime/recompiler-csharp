using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string IndexedTransitionName = "IndexedTransition_000F5_80F5";
    private const string IndexedTransitionPath = "Rules/" + IndexedTransitionName + "/Transition.cs";
    private const string IndexedTransitionRule = IndexedTransitionName + ".Transition.Next";

    private NromCartridge IndexedTransitionImage(string field = "FF04", string table = "F081",
        string target = "FF04", string register = "A8", bool enableInterrupts = false)
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("48AD15406840").CopyTo(image.Bytes, 16 + 0x6100);
        var main = enableInterrupts switch
        {
            true => "58A20320F5804C06E0",
            false => "A20320F5804C05E0"
        };
        Convert.FromHexString(main).CopyTo(image.Bytes, 16 + 0x6000);
        Convert.FromHexString("A8A942EA9DFF0460").CopyTo(image.Bytes, 16 + 0x20F8);
        Convert.FromHexString($"BD{field}{register}B9{table}9D{target}60").CopyTo(image.Bytes, 16 + 0xF5);
        for (var value = 0; value < 256; value++)
        {
            image.Bytes[16 + 0x1F0 + value] = (byte)(255 - value);
        }
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void indexed_transition_should_link_the_lookup_and_preserve_both_page_crossings()
    {
        // Arrange
        var cartridge = IndexedTransitionImage();
        var files = Trace(cartridge, 1);
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(files);

        // Act
        foreach (var value in new byte[] { 0, 15, 16, 127, 254, 255 })
        {
            var expected = RunIndexedTransition(cartridge, timed, value);
            var actual = RunIndexedTransition(cartridge, game, value);

            // Assert
            Assert.That(actual.Console.Peek(0x502), Is.EqualTo(255 - value));
            Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(actual.Bus.SequenceEqual(expected.Bus), Is.True);
            Assert.That(actual.Visits, Is.EqualTo(new[] { new RuleVisit(0x80F5, 0xF5, IndexedTransitionRule, "Called") }));
        }
        Assert.That(files.ContainsKey(IndexedTransitionPath), Is.True);
        Assert.That(files["decisions.tsv"], Does.Contain("Lookup\t80F9\t000F9"));
    }

    [Test]
    public void indexed_transition_should_reject_unrelated_writes_and_cross_bank_tables()
    {
        // Arrange
        var mismatches = new[]
        {
            IndexedTransitionImage(target: "FE04"), IndexedTransitionImage(register: "EA"),
            IndexedTransitionImage(table: "F09F"), IndexedTransitionImage(table: "F000"),
            IndexedTransitionImage(field: "0107", target: "0107")
        };
        foreach (var cartridge in mismatches)
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files.ContainsKey(IndexedTransitionPath), Is.False);
        }
    }

    [Test]
    public void indexed_transition_should_use_an_edit_only_when_linked()
    {
        // Arrange
        var cartridge = IndexedTransitionImage();
        var files = Trace(cartridge, 1);
        files[IndexedTransitionPath] = files[IndexedTransitionPath].Replace("=> table[current]", "=> current");
        var game = CompileGameSources(files);

        // Act
        var live = RunIndexedTransition(cartridge, game, 37);
        var hooked = RunIndexedTransition(cartridge, game, 37, hook: true);

        // Assert
        Assert.That(live.Console.Peek(0x502), Is.EqualTo(37));
        Assert.That(live.Visits.Single().Execution, Is.EqualTo("Called"));
        Assert.That(hooked.Console.Peek(0x502), Is.EqualTo(218));
        Assert.That(hooked.Visits.Single().Execution, Is.EqualTo("Instruction hook"));
    }

    [Test]
    public void indexed_transition_should_resume_at_each_frame_boundary()
    {
        // Arrange
        var cartridge = IndexedTransitionImage();
        var game = CompileGameSources(Trace(cartridge, 1));
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var bus = RunIndexedTransition(cartridge, timed, 37).Bus;
        var start = bus.First(access => access.Address == 0x80F5).Cycle;

        // Act
        foreach (var cut in new[] { 1, 5, 6, 7, 8, 12 })
        {
            var delay = DendyConsole.FirstFrameCycles - (int)start - (int)DendyConsole.PowerOn(cartridge).Cycles - cut;
            var expected = RunIndexedTransition(cartridge, timed, 37, delay);
            var actual = RunIndexedTransition(cartridge, game, 37, delay);

            // Assert
            Assert.That(actual.Bus.SequenceEqual(expected.Bus), Is.True, $"Cut at {cut}");
            Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(actual.Console.Peek(0x502), Is.EqualTo(218));
            Assert.That(actual.Visits.Single().Execution, Is.EqualTo("Frame boundary"), $"Cut at {cut}");
        }
    }

    [Test]
    public void indexed_transition_should_read_the_overridden_table_at_the_mapped_offset()
    {
        // Arrange
        var cartridge = IndexedTransitionImage();
        var game = CompileGameSources(Trace(cartridge, 1));
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        void Override(DendyConsole console, BusAccess access)
        {
            if (access is { Address: 0x502, Kind: BusAccessKind.Read })
            {
                console.DefineTable(0x1F0 + 37, [91]);
            }
        }

        // Act
        var expected = RunIndexedTransition(cartridge, timed, 37, observe: Override);
        var actual = RunIndexedTransition(cartridge, game, 37, observe: Override);

        // Assert
        Assert.That(actual.Console.Peek(0x502), Is.EqualTo(91));
        Assert.That(actual.Bus.SequenceEqual(expected.Bus), Is.True);
        Assert.That(actual.Visits.Single().Execution, Is.EqualTo("Called"));
    }

    [Test]
    public void indexed_transition_should_yield_when_the_instruction_bank_changes()
    {
        // Arrange
        var cartridge = IndexedTransitionImage();
        var game = CompileGameSources(Trace(cartridge, 1));

        // Act
        var actual = RunIndexedTransition(cartridge, game, 37, observe: (console, access) =>
        {
            if (access is { Address: 0x502, Kind: BusAccessKind.Read })
            {
                console.Write(0x8000, 6);
                console.Write(0x8001, 1);
            }
        });

        // Assert
        Assert.That(actual.Console.Peek(0x502), Is.EqualTo(0x42));
        Assert.That(actual.Visits.Single().Execution, Is.EqualTo("Changed mapping"));
    }

    [Test]
    public void indexed_transition_should_yield_at_an_interrupt_and_resume_the_lookup()
    {
        // Arrange
        var cartridge = IndexedTransitionImage(enableInterrupts: true);
        var game = CompileGameSources(Trace(cartridge, 1));
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var bus = RunIndexedTransition(cartridge, timed, 37).Bus;
        var delay = 29829 - (int)bus.First(access => access.Address == 0x502).Cycle;

        // Act
        var expected = RunIndexedTransition(cartridge, timed, 37, delay);
        var actual = RunIndexedTransition(cartridge, game, 37, delay);

        // Assert
        Assert.That(actual.Bus.Any(access => access.Address == 0xE100), Is.True);
        Assert.That(actual.Bus.SequenceEqual(expected.Bus), Is.True);
        Assert.That(actual.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(actual.Console.Peek(0x502), Is.EqualTo(218));
        Assert.That(actual.Visits.Single().Execution, Is.EqualTo("Interrupt"));
    }

    private (List<BusAccess> Bus, List<RuleVisit> Visits, DendyConsole Console) RunIndexedTransition(
        NromCartridge cartridge, IRecompiledProgram program, byte value, int delay = 0, bool hook = false,
        Action<DendyConsole, BusAccess>? observe = null)
    {
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x502, value);
        var bus = new List<BusAccess>();
        var visits = new List<RuleVisit>();
        console.Cpu.BusAccessed += access =>
        {
            bus.Add(access);
            observe?.Invoke(console, access);
        };
        console.Cpu.RuleCompleted += visits.Add;
        if (hook)
        {
            console.AfterInstruction(0xF9, (frame, pc, offset, ram, state) => { });
        }
        for (var i = 0; i < delay; i++)
        {
            console.Read(0);
        }
        console.RunFrame(program);
        if (console.Cpu.ProgramCounter != 0xE005)
        {
            console.RunFrame(program);
        }
        return (bus, visits, console);
    }
}
