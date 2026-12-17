using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private const string AwardName = "DecimalAward_000D6_80D6";
    private const string AwardPath = "Rules/" + AwardName + "/DecimalAward.cs";
    private const string AwardRule = AwardName + ".DecimalAward.Apply";

    private NromCartridge AwardImage(string bonusField = "4502", string bonusLoad = "FE02",
        string finalStore = "FE02", string amount = "05", string check = "01", string mode = "03")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E2").CopyTo(image.Bytes, 16 + 0x7FFA);
        Convert.FromHexString("AD154040").CopyTo(image.Bytes, 16 + 0x6200);
        Convert.FromHexString("8D470260").CopyTo(image.Bytes, 16 + 0x6100);
        Convert.FromHexString($"A9058D0103A9{amount}A2035820D6804C0DE0").CopyTo(image.Bytes, 16 + 0x6000);
        image.Bytes[16 + 0x20D6] = 0x60;
        Convert.FromHexString($"AC4002C0{mode}F037E001D01848BD{bonusLoad}29{check}F00FAD{bonusField}C907F008" +
            $"EE{bonusField}A92A2000E168187DFE02C90A901038E90A9DFE02A901E000F007CA4CDD809D{finalStore}60")
            .CopyTo(image.Bytes, 16 + 0xD6);
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void decimal_award_should_recover_the_digit_loop_and_bonus_as_an_independent_function()
    {
        // Arrange
        var files = Trace(AwardImage(), 1);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));

        // Act
        var compilation = CSharpCompilation.Create("Award", [CSharpSyntaxTree.ParseText(files[AwardPath])],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);

        // Assert
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{AwardName}.DecimalAward", true)!;
        var apply = type.GetMethod("Apply")!.CreateDelegate<Func<Span<byte>, byte, byte, byte,
            (int Written, bool Overflow, bool CheckLives, bool Bonus)>>(Activator.CreateInstance(type));
        byte[] digits = [0, 1, 9, 5];
        Assert.That(apply(digits, 5, 3, 2), Is.EqualTo((0, false, false, false)));
        Assert.That(digits, Is.EqualTo(new byte[] { 0, 1, 9, 5 }));
        Assert.That(apply(digits, 5, 0, 2), Is.EqualTo((3, false, true, true)));
        Assert.That(digits, Is.EqualTo(new byte[] { 0, 2, 0, 0 }));
        digits = [9, 9, 9, 9];
        Assert.That(apply(digits, 1, 0, 7), Is.EqualTo((4, true, true, false)));
        Assert.That(digits, Is.EqualTo(new byte[4]));
        for (var value = 0; value < 256; value++)
        {
            for (var amount = 0; amount < 256; amount++)
            {
                digits[0] = (byte)value;
                var sum = (value + amount) & 255;
                var carry = sum >= 10;
                if (carry)
                {
                    sum -= 10;
                }
                var award = apply(digits.AsSpan(0, 1), (byte)amount, 0, 0);
                if (award != (1, carry, false, false) || digits[0] != sum)
                {
                    Assert.Fail($"Unexpected award for {value} plus {amount}");
                }
            }
        }
        Assert.That(files["Rules/README.txt"], Does.Contain(AwardPath));
        Assert.That(files["decisions.tsv"], Does.Contain($"{AwardName}\tCaller\tE00A\t0600A"));
        Assert.That(files["decisions.tsv"], Does.Contain("Recompiled/Unresolved/"));
        Assert.That(files["recovery.tsv"], Does.Contain($"\tRule\t{AwardRule}"));
        Assert.That(((IRuleMap)CompileGameSources(files)).RuleLocations,
            Does.Contain(new RuleLocation(0x80D6, 0xD6, AwardRule, AwardPath)));
    }

    [Test]
    public void decimal_award_should_require_observed_carry_and_matching_mapped_bonus_and_store_fields()
    {
        // Arrange
        foreach (var cartridge in new[]
        {
            AwardImage(amount: "01"), AwardImage(finalStore: "FD02"), AwardImage(bonusField: "FE02"),
            AwardImage(bonusLoad: "FF02"), AwardImage(check: "02"), AwardImage(bonusField: "0220")
        })
        {
            // Act
            var files = Trace(cartridge, 1);

            // Assert
            Assert.That(files["recovery.tsv"], Does.Contain("80D6\t000D6"));
            Assert.That(files.ContainsKey(AwardPath), Is.False);
        }
    }

    private (List<BusAccess> Bus, List<RuleVisit> Visits, DendyConsole Console) RunAward(
        NromCartridge cartridge, IRecompiledProgram game, byte digit = 2, byte lives = 2, byte mode = 0,
        int delay = 0, bool hook = false)
    {
        var console = DendyConsole.PowerOn(cartridge);
        console.Write(0x2FE, 9);
        console.Write(0x2FF, digit);
        console.Write(0x300, 9);
        console.Write(0x245, lives);
        console.Write(0x240, mode);
        var visits = new List<RuleVisit>();
        var bus = new List<BusAccess>();
        console.Cpu.RuleCompleted += visits.Add;
        console.Cpu.BusAccessed += bus.Add;
        if (hook)
        {
            console.AfterInstruction(0xFA, (frame, pc, offset, ram, state) => { });
        }
        for (var i = 0; i < delay; i++)
        {
            console.Read(0);
        }
        console.RunFrame(game);
        if (console.Cpu.ProgramCounter != 0xE00D)
        {
            console.RunFrame(game);
        }
        return (bus, visits, console);
    }

    [Test]
    public void decimal_award_should_preserve_life_writes_sound_and_arithmetic_flags()
    {
        // Arrange
        var cartridge = AwardImage();
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(Trace(cartridge, 1));

        // Act
        foreach ((byte digit, byte lives, byte mode, bool bonus) in new (byte, byte, byte, bool)[]
        {
            (2, 2, 0, false), (1, 2, 0, true), (9, 7, 0, false), (9, 8, 0, true),
            (1, 2, 3, false), (255, 7, 0, false), (128, 2, 0, false)
        })
        {
            var expected = RunAward(cartridge, timed, digit, lives, mode);
            var live = RunAward(cartridge, game, digit, lives, mode);

            // Assert
            Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True, $"Digit {digit} lives {lives} mode {mode}");
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            var execution = bonus switch { true => "Bonus call", false => "Called" };
            Assert.That(live.Visits, Is.EqualTo(new[] { new RuleVisit(0x80D6, 0xD6, AwardRule, execution) }));
            var writes = live.Bus.Where(access => access is { Address: 0x245, Kind: BusAccessKind.Write });
            if (bonus)
            {
                Assert.That(writes.Select(access => access.Value), Is.EqualTo(new[] { lives, lives + 1 }));
                Assert.That(live.Console.Peek(0x247), Is.EqualTo(0x2A));
            }
            else
            {
                Assert.That(writes, Is.Empty);
                Assert.That(live.Console.Peek(0x247), Is.Zero);
            }
        }
    }

    [Test]
    public void decimal_award_should_resume_from_live_state_on_interrupts_and_frame_cuts()
    {
        // Arrange
        var cartridge = AwardImage();
        var timed = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var game = CompileGameSources(Trace(cartridge, 1));
        var trace = RunAward(cartridge, timed).Bus;
        var beforeLoad = DendyConsole.PowerOn(cartridge).Cycles + 5 +
            trace.First(access => access.Address == 0x80D6).Cycle - 1;
        var read = trace.First(access => access is { Address: 0x301, Kind: BusAccessKind.Read });
        var interrupt = 29829 - (int)read.Cycle;

        // Act
        var expected = RunAward(cartridge, timed, delay: interrupt);
        var live = RunAward(cartridge, game, delay: interrupt);

        // Assert
        Assert.That(live.Bus.Any(access => access.Address == 0xE200), Is.True);
        Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True);
        Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
        Assert.That(live.Visits.Single().Execution, Is.EqualTo("Interrupt"));
        foreach (var cut in new[] { 1, 5, 9, 19, 25, 30, 36, 43, 55, 88, 93, 103 })
        {
            var delay = DendyConsole.FirstFrameCycles - (int)beforeLoad - cut;
            expected = RunAward(cartridge, timed, delay: delay);
            live = RunAward(cartridge, game, delay: delay);
            Assert.That(live.Bus.SequenceEqual(expected.Bus), Is.True, $"Cut at {cut}");
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits.Single().Execution, Is.EqualTo("Frame boundary"), $"Cut at {cut}");
        }
    }

    [Test]
    public void decimal_award_should_use_edits_only_on_full_calls_in_the_matching_bank()
    {
        // Arrange
        var cartridge = AwardImage();
        var files = Trace(cartridge, 1);
        files[AwardPath] = files[AwardPath].Replace("digits[index] + amount", "digits[index] + amount + 1");
        var edited = CompileGameSources(files);
        var step = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        step.Cpu.RuleCompleted += visits.Add;
        var switched = DendyConsole.PowerOn(cartridge);
        switched.Cpu.RuleCompleted += visits.Add;
        switched.Cpu.BusAccessed += access =>
        {
            if (access.Address == 0xE00C)
            {
                switched.Write(0x8000, 6);
                switched.Write(0x8001, 1);
            }
        };

        // Act
        var changed = RunAward(cartridge, edited);
        var hooked = RunAward(cartridge, edited, hook: true);
        for (var i = 0; i < 7; i++)
        {
            edited.Step(step.Cpu);
        }
        step.RunFrame(edited);
        switched.RunFrame(edited);

        // Assert
        Assert.That(changed.Console.Peek(0x301), Is.EqualTo(1));
        Assert.That(hooked.Console.Peek(0x301), Is.Zero);
        Assert.That(hooked.Visits.Single().Execution, Is.EqualTo("Instruction hook"));
        Assert.That(step.Peek(0x301), Is.Zero);
        Assert.That(switched.ProgramOffset(0x80D6), Is.EqualTo(0x20D6));
        Assert.That(switched.Peek(0x301), Is.EqualTo(5));
        Assert.That(visits.Single().Execution, Is.EqualTo("Single step"));
    }
}
