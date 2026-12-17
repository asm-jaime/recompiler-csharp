using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string ChoiceName = "Input_00080_8080";
    private const string ChoicePath = "Rules/" + ChoiceName + "/InputChoice.cs";
    private delegate (bool First, bool Second, bool? Action) SelectInput(byte buttons, byte firstMask,
        byte secondMask, bool previousSecond, bool latched);

    private NromCartridge InputChoiceImage(string action = "0703", string extra = "")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("00E1").CopyTo(image.Bytes, 16 + 0x7FFE);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6100);
        var main = Convert.FromHexString("A9088D0403A9048D0503" +
            "A9008D0003208080A9188D0003208080A9148D0003208080" +
            $"A90C8D0003208080A9008D0003208080{extra}208080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        image.Bytes[16 + 0x2080] = 0x60;
        Convert.FromHexString("AD0203D010AD00032D0403F008A9FF8D01034CAA80A9008D0103" +
            "AD00032D0503F008A9FF8D02034CAF80A9008D0203AD00032930F010AD0603D013" +
            $"A9FF8D06038D{action}4CCE80A9008D{action}8D060360").CopyTo(image.Bytes, 16 + 0x80);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void input_choice_should_use_live_masks_prior_direction_and_latch_in_standalone_and_live_calls()
    {
        // Arrange
        var cartridge = InputChoiceImage();
        var files = Trace(cartridge, 1);
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("InputChoice", [CSharpSyntaxTree.ParseText(files[ChoicePath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        var expected = RunMovement(cartridge, original);
        var live = RunMovement(cartridge, CompileGameSources(files));

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{ChoiceName}.InputChoice", true)!;
        var select = type.GetMethod("Select")!.CreateDelegate<SelectInput>(Activator.CreateInstance(type));
        Assert.That(select(3, 1, 2, false, false), Is.EqualTo((true, false, (bool?)false)));
        Assert.That(select(3, 1, 2, true, false), Is.EqualTo((false, true, (bool?)false)));
        Assert.That(select(0x18, 8, 4, false, true), Is.EqualTo((true, false, (bool?)null)));
        Assert.That(select(0x24, 8, 4, false, false), Is.EqualTo((false, true, (bool?)true)));
        Assert.That(live.Bus, Is.EqualTo(expected.Bus));
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 6)));
        Assert.That(files["Rules/README.txt"], Does.Contain("InputChoice.Select"));
    }

    [Test]
    public void input_choice_should_resume_at_the_exact_instruction_after_frame_cuts()
    {
        // Arrange
        var cartridge = InputChoiceImage();
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var visits = new List<RuleVisit>();

        // Act
        foreach (var cycles in new[] { 31, 52, 76, 117, 151, 172, 219, 252, 278, 335, 376, 401, 459 })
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
    public void input_choice_should_reject_aliased_stack_and_mirrored_action_fields()
    {
        // Arrange
        foreach (var action in new[] { "0103", "0603", "C001", "010B" })
        {
            var cartridge = InputChoiceImage(action);

            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("Dendy\t80C0\t"));
            Assert.That(files.ContainsKey(ChoicePath), Is.False);
        }
    }

    [Test]
    public void input_choice_should_apply_direction_and_action_edits_only_in_unhooked_calls()
    {
        // Arrange
        var cartridge = InputChoiceImage();
        var files = Trace(cartridge, 1);
        files[ChoicePath] = files[ChoicePath]
            .Replace("!previousSecond && (buttons & firstMask) != 0", "buttons == 0")
            .Replace("return (first, second, false);", "return (first, second, true);");
        var program = CompileGameSources(files);
        var hooked = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0x80, (frame, pc, offset, ram, state) => { });

        // Act
        var live = RunMovement(cartridge, program);
        hooked.RunFrame(program);

        // Assert
        Assert.That(live.Console.Peek(0x301), Is.EqualTo(255));
        Assert.That(live.Console.Peek(0x302), Is.Zero);
        Assert.That(live.Console.Peek(0x306), Is.EqualTo(255));
        Assert.That(live.Console.Peek(0x307), Is.EqualTo(255));
        Assert.That(hooked.Peek(0x301), Is.Zero);
        Assert.That(hooked.Peek(0x306), Is.Zero);
        Assert.That(hooked.Peek(0x307), Is.Zero);
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 6)));
    }

    [Test]
    public void input_choice_should_keep_an_alternate_bank_on_the_timed_path()
    {
        // Arrange
        var cartridge = InputChoiceImage(extra: "A9068D0080A9018D1640A9008D1640AD164029018D0180");
        var files = Trace(cartridge, 1);
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        console.PlayerOne = 1;
        console.Cpu.RuleCompleted += visits.Add;

        // Act
        console.RunFrame(CompileGameSources(files));

        // Assert
        Assert.That(console.ProgramOffset(0x8080), Is.EqualTo(0x2080));
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Called", 5)));
    }

    [Test]
    public void input_choice_should_yield_to_an_audio_interrupt_and_resume_the_timed_path()
    {
        // Arrange
        var cartridge = InputChoiceImage(extra: "58");
        var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var program = CompileGameSources(Trace(cartridge, 1));
        var baseline = RunMovement(cartridge, original);
        var lastEntry = baseline.Bus.Last(access => access.Address == 0x8080).Cycle;
        var visits = new List<RuleVisit>();

        (List<BusAccess> Bus, CpuState State) Run(IRecompiledProgram game)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            var start = console.Cycles + 29829 - lastEntry - 23;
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
