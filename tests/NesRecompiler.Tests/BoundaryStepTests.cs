using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private NromCartridge BoundaryStepImage(bool increasing, bool changesOffset, string field = "E502",
        string beforeLastCall = "")
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        Convert.FromHexString("00E000E000E0").CopyTo(image.Bytes, 16 + 0x7FFA);
        var (position, offset, branch, step) = increasing switch
        {
            true => ("12", "FF", "B0", "EE"),
            false => ("13", "00", "90", "CE")
        };
        var main = Convert.FromHexString($"A9008D6002208080A9{position}8DFC02A9{offset}8DE502A9018D6002" +
            $"208080{beforeLastCall}208080");
        main.CopyTo(image.Bytes, 16 + 0x6000);
        new byte[] { 0x4C, (byte)main.Length, 0xE0 }.CopyTo(image.Bytes, 16 + 0x6000 + main.Length);
        var body = changesOffset switch
        {
            true => $"AD6002F010ADFC02C913{branch}06{step}FC024C9580{step}{field}60",
            false => $"AD6002F00AADFC02C913{branch}03{step}FC0260"
        };
        Convert.FromHexString(body).CopyTo(image.Bytes, 16 + 0x80);
        return NromCartridge.FromINes(image.Bytes);
    }

    private T StandaloneMovement<T>(string source) where T : Delegate
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Boundary", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType($"Recovered.{MovementName}.Movement", true)!;
        return type.GetMethod("Move")!.CreateDelegate<T>(Activator.CreateInstance(type));
    }

    [Test]
    public void boundary_step_should_stop_without_writing_or_changing_live_flags_at_the_limit()
    {
        // Arrange
        foreach (var increasing in new[] { true, false })
        {
            var cartridge = BoundaryStepImage(increasing, false);
            var files = Trace(cartridge, 1);
            var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

            // Act
            var expected = RunMovement(cartridge, original);
            var live = RunMovement(cartridge, CompileGameSources(files));
            var move = StandaloneMovement<Func<byte, byte?>>(files[MovementPath]);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Inactive input", "Called", "Called" }));
            Assert.That(files["Rules/README.txt"], Does.Contain("stops at the boundary").And.Not.Contain("ObjectCount"));
            for (var position = 0; position < 256; position++)
            {
                var next = move((byte)position);
                if (increasing == (position < 19))
                {
                    Assert.That(next, Is.EqualTo(position + (increasing switch { true => 1, false => -1 })));
                }
                else
                {
                    Assert.That(next, Is.Null);
                }
            }
        }
    }

    [Test]
    public void boundary_step_should_change_only_the_offset_with_byte_wrap_at_the_limit()
    {
        // Arrange
        foreach (var increasing in new[] { true, false })
        {
            var cartridge = BoundaryStepImage(increasing, true);
            var files = Trace(cartridge, 1);
            var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);

            // Act
            var expected = RunMovement(cartridge, original);
            var live = RunMovement(cartridge, CompileGameSources(files));
            var move = StandaloneMovement<Func<byte, byte, (byte? Position, byte Offset)>>(files[MovementPath]);

            // Assert
            Assert.That(live.Bus, Is.EqualTo(expected.Bus));
            Assert.That(live.Console.Cpu.State, Is.EqualTo(expected.Console.Cpu.State));
            Assert.That(live.Visits.Select(visit => visit.Execution), Is.EqualTo(new[] { "Inactive input", "Called", "Called" }));
            Assert.That(files["Rules/README.txt"], Does.Contain("offset").And.Not.Contain("ObjectCount"));
            Assert.That(live.Console.Peek(0x2E5), Is.EqualTo(increasing switch { true => 0, false => 255 }));
            for (var position = 0; position < 256; position++)
            {
                var offset = increasing switch { true => byte.MaxValue, false => byte.MinValue };
                var next = move((byte)position, offset);
                if (increasing == (position < 19))
                {
                    Assert.That(next.Position, Is.EqualTo(position + (increasing switch { true => 1, false => -1 })));
                    Assert.That(next.Offset, Is.EqualTo(offset));
                }
                else
                {
                    Assert.That(next.Position, Is.Null);
                    Assert.That(next.Offset, Is.EqualTo(255 - offset));
                }
            }
        }
    }

    [Test]
    public void boundary_step_should_reject_aliases_and_missing_edge_visits()
    {
        // Arrange
        var alias = BoundaryStepImage(true, true, "FC02");
        var request = BoundaryStepImage(true, true, "6002");
        var partial = BoundaryStepImage(true, false, beforeLastCall: "A9008DFC02");

        // Act
        var maps = new[] { alias, request, partial }.Select(image => Trace(image, 1)).ToArray();

        // Assert
        foreach (var files in maps)
        {
            Assert.That(files.ContainsKey(MovementPath), Is.False);
        }
    }

    [Test]
    public void boundary_step_should_resume_at_instruction_boundaries_in_both_paths()
    {
        // Arrange
        foreach (var changesOffset in new[] { true, false })
        {
            var cartridge = BoundaryStepImage(true, changesOffset);
            var files = Trace(cartridge, 1);
            var original = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var program = CompileGameSources(files);
            var visits = new List<RuleVisit>();

            // Act
            foreach (var cycles in new[] { 17, 59, 66, 73, 81, 99, 107, 112, 118 })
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
    }

    [Test]
    public void boundary_step_should_use_an_offset_edit_only_on_the_edge_path()
    {
        // Arrange
        var cartridge = BoundaryStepImage(true, true);
        var files = Trace(cartridge, 1);
        var original = CompileGameSources(files);
        files["Change.cs"] = """
            namespace Recovered.Movement_00080_8080;

            public sealed partial class Movement
            {
                partial void AdjustOffset(byte offset, ref byte shifted)
                {
                    shifted = unchecked((byte)(offset + 3));
                }
            }
            """;
        var edited = CompileGameSources(files);

        // Act
        var initial = RunMovement(cartridge, original);
        var changed = RunMovement(cartridge, edited);
        var hooked = DendyConsole.PowerOn(cartridge);
        var visits = new List<RuleVisit>();
        hooked.Cpu.RuleCompleted += visits.Add;
        hooked.AfterInstruction(0x92, (frame, pc, offset, ram, state) => { });
        hooked.RunFrame(edited);

        // Assert
        Assert.That(changed.Console.Peek(0x2E5), Is.EqualTo(2));
        Assert.That(changed.Console.Peek(0x2FC), Is.EqualTo(19));
        var differences = initial.Bus.Zip(changed.Bus).Where(pair => pair.First != pair.Second).ToArray();
        Assert.That(differences.Length, Is.EqualTo(1));
        Assert.That(differences[0].Second.Address, Is.EqualTo(0x2E5));
        Assert.That(differences[0].Second.Kind, Is.EqualTo(BusAccessKind.Write));
        Assert.That(hooked.Peek(0x2E5), Is.Zero);
        Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("Instruction hook", 3)));
    }
}
