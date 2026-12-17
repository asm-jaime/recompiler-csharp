using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string ContactName = "Contact_000F0_80F0";
    private const string ContactPath = "Rules/" + ContactName + "/Contact.cs";
    private delegate (bool WithinX, bool Hit) CheckContact(byte x, byte y, byte otherX, byte otherY,
        byte limitX, byte limitY);

    private NromCartridge ContactImage(string result = "2602", string subtract = "2002",
        string secondY = "03", string extra = "")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E1").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        image.Bytes[16 + 0x20F0] = 0x60;
        var main = Convert.FromHexString($"A9028D2002A9{secondY}8D2102A9068D2202A9078D2302A9048D24028D2502" +
            "20F080A9058D200220F080A9058D210220F080A9068D2002A9078D210220F080" +
            $"A9FF8D2002{extra}20F080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        Convert.FromHexString($"A9008D{result}AD2002CD2202900738ED22024C0B81AD220238ED{subtract}CD2402B020" +
            $"AD2102CD2302900738ED23024C2681AD230238ED2102CD2502B005A97E8D{result}60")
            .CopyTo(image.Bytes, 16 + 0xF0);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void contact_should_use_strict_unsigned_distances_and_stop_after_horizontal_rejection()
    {
        // Arrange
        var cartridge = ContactImage();
        var files = Trace(cartridge, 1);
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("Contact", [CSharpSyntaxTree.ParseText(files[ContactPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var expected = RunMovement(cartridge, original);
        var live = RunMovement(cartridge, CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{ContactName}.Contact", true)!;
        var test = type.GetMethod("Test")!.CreateDelegate<CheckContact>(Activator.CreateInstance(type));
        Assert.That(test(0, 0, 255, 0, 255, 1), Is.EqualTo((false, false)));
        Assert.That(test(255, 0, 0, 0, 2, 1), Is.EqualTo((false, false)));
        Assert.That(test(2, 7, 5, 3, 4, 4), Is.EqualTo((true, false)));
        Assert.That(test(5, 3, 2, 7, 4, 5), Is.EqualTo((true, true)));
        Assert.That(test(0, 0, 0, 0, 1, 0), Is.EqualTo((true, false)));
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Bus.Where(access => access is { Address: 0x226, Kind: BusAccessKind.Write })
            .Select(access => access.Value), Is.EqualTo(new byte[] { 0, 0, 0, 126, 0, 126, 0 }));
        Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 5)));
        Assert.That(files["Rules/README.txt"], Does.Contain("Contact.Test"));
    }

    [Test]
    public void contact_should_require_distinct_fields_both_directions_and_matching_subtractions()
    {
        // Arrange
        foreach (var cartridge in new[]
            { ContactImage("2402"), ContactImage(subtract: "2102"), ContactImage(secondY: "09") })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("Dendy\t80F0\t"));
            Assert.That(files.ContainsKey(ContactPath), Is.False);
        }
    }

    [Test]
    public void contact_should_apply_an_edited_limit_while_instruction_hooks_keep_original_branches()
    {
        // Arrange
        var cartridge = ContactImage();
        var files = Trace(cartridge, 1);
        files[ContactPath] = files[ContactPath].Replace("< limitY", "<= limitY");
        var game = CompileGameSources(files);
        var hooked = DendyConsole.PowerOn(cartridge);
        var bus = new List<BusAccess>();
        var visits = new List<RuleVisit>();
        hooked.Cpu.BusAccessed += bus.Add;
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0xF0, (frame, pc, offset, ram, state) => { });

        // Act
        var live = RunMovement(cartridge, game);
        hooked.RunFrame(game);

        // Assert
        Assert.That(live.Bus.Count(access => access is
            { Address: 0x226, Kind: BusAccessKind.Write, Value: 126 }), Is.EqualTo(3));
        Assert.That(bus.Count(access => access is
            { Address: 0x226, Kind: BusAccessKind.Write, Value: 126 }), Is.EqualTo(2));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 5)));
    }

    [Test]
    public void contact_should_resume_across_frame_cuts_and_check_the_live_bank()
    {
        // Arrange
        var cartridge = ContactImage(extra: "A9068D0080A9018D1640A9008D1640AD164029018D0180");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.PlayerOne = 1;
        console.Cpu.RuleCompleted += visits.Add;
        var cuts = new List<RuleVisit>();

        // Act
        console.RunFrame(program);
        foreach (var cycles in new[] { 41, 49, 57, 62, 71, 112, 127, 143, 152, 160, 187, 223, 242, 254, 303, 338 })
        {
            var expected = RunMovement(cartridge, original, cycles);
            var live = RunMovement(cartridge, program, cycles);
            cuts.AddRange(live.Visits);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        }
        Assert.That(console.ProgramOffset(0x80F0), Is.EqualTo(0x20F0));
        Assert.That(console.Peek(0x226), Is.EqualTo(126));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 4)));
        Assert.That(cuts.Select(visit => visit.Execution), Does.Contain("Frame boundary"));
    }

    [Test]
    public void contact_should_yield_to_an_interrupt_after_clearing_the_result()
    {
        // Arrange
        var cartridge = ContactImage(extra: "58");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var baseline = RunMovement(cartridge, original);
        var clear = baseline.Bus.Last(access => access is { Address: 0x226, Kind: BusAccessKind.Write });
        var visits = new List<RuleVisit>();

        (List<BusAccess> Bus, CpuState State) Run(IRecompiledProgram game)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            var start = console.Cycles + 29829 - clear.Cycle;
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
}
