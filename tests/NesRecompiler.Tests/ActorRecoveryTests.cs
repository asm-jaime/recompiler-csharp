using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void controller_evidence_should_link_live_slots_to_tied_later_or_missing_probe_results()
    {
        // Arrange
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });
        var names = new Dictionary<string, string> { ["Actor_0300_0310"] = "Walker" };
        var caller = """
            using NesRecompiler.Runtime;
            using Recovered.Walker;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var evidence = new ControllerEvidence();
                    record($"{evidence.ForSlot(0)} {evidence.ForSlot(1)} {evidence.ForSlot(2)}");
                    record($"{evidence.ForSlot(0, Button.Right)} {evidence.ForSlot(1, Button.Down)}");
                    foreach (var probe in evidence.Probes)
                    {
                        record($"{probe.Button} {probe.HeldFrom} {probe.FirstChange} {probe.Slot}");
                    }
                }
            }
            """;
        string[] Observe()
        {
            var files = new ProjectSource().Write(compilation, cartridge, map, names);
            CompileGameSources(files, caller, out var watch);
            var result = new List<string>();
            watch(DendyConsole.PowerOn(cartridge), result.Add);
            return result.ToArray();
        }

        // Act
        map.Responses.Clear();
        var missing = Observe();
        var left = new InputResponse("Left", 0x300, 2, 2, "different", 0, 64, null, null);
        map.Responses.Add(left);
        map.Responses.Add(left with { Button = "Down", Address = 0x311, First = 5 });
        map.Responses.Add(left with { Button = "Left", Address = 0x311, First = 1 });
        var first = Observe();
        map.Responses.Add(left with { Address = 0x301 });
        var tied = Observe();

        // Assert
        Assert.That(missing, Is.EqualTo(new[] { "Unknown Unknown Unknown", "Unknown Unknown" }));
        Assert.That(first, Is.EqualTo(new[]
        {
            "Earliest Later Unknown", "Unknown Earliest", $"Left {map.ProbeStart} 2 0", $"Down {map.ProbeStart} 5 1"
        }));
        Assert.That(tied[0], Is.EqualTo("Tied Tied Unknown"));
        Assert.That(tied[3], Is.EqualTo($"Left {map.ProbeStart} 2 1"));
    }

    [Test]
    public void actor_alias_should_not_shadow_a_generated_example_type()
    {
        // Arrange
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 4, []);
        var names = new Dictionary<string, string> { ["Actor_0300_0310"] = "DrawingExample" };

        // Act
        void Write() => new ProjectSource().Write(compilation, cartridge, map, names);

        // Assert
        Assert.Throws<InvalidDataException>(Write);
    }

    [Test]
    public void step_examples_should_link_checks_to_drawing_when_sprite_slots_change()
    {
        // Arrange
        var cartridge = DirectionTable("b5 40", "a5 16 a2 01 85 16");

        // Act
        var files = Trace(cartridge, 6);

        // Assert
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("Checks: [0]").And.Contain("UploadFrame: 3")
            .And.Contain("Sprite: 1").And.Contain("Sprite: 3"));
        Assert.That(files["decisions.tsv"], Does.Contain("Caller").And.Contain("DrawX").And.Contain("DrawY"));
        Assert.That(files["drawing.tsv"], Does.Contain("Actor_0300_0310\t3\t0\t1")
            .And.Contain("Actor_0300_0310\t4\t0\t3"));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    [Test]
    public void reused_scratch_and_unrelated_arrays_should_not_supply_a_live_actor()
    {
        // Arrange
        var reused = DirectionTable("85 30");
        var unrelated = Cartridge("""
            a2 01 a0 00
            86 15 bd 00 03 85 30 bd 10 03 85 31 a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            bd 20 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 d5
            a9 02 8d 14 40 4c 34 80
            """);

        // Act
        var overwritten = Trace(reused, 6);
        var different = Trace(unrelated, 1);

        // Assert
        Assert.That(overwritten.ContainsKey("drawing.tsv"), Is.False);
        Assert.That(different.ContainsKey("drawing.tsv"), Is.False);
    }

    [Test]
    public void paired_load_helper_should_return_to_the_caller_before_committing_the_step()
    {
        // Arrange
        var cartridge = Cartridge("""
            a2 01 a0 00
            86 15 20 30 80 a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 dc
            a9 02 8d 14 40 4c 2d 80
            bd 00 03 85 30 bd 10 03 85 31 60
            """);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["movement.tsv"], Does.Not.Contain("SkippedPair"));
        Assert.That(files["movement.tsv"], Does.Contain("Committed"));
    }

    [Test]
    public void movement_examples_should_show_turn_without_displacement_and_separate_drawing_copies()
    {
        // Arrange
        var cartridge = DirectionTable("a5 40", "85 40 a2 01 84 16");
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("ObservedSlots").And.Contain("DrawingExample")
            .And.Contain("ScreenX").And.Contain("P1Probe").And.Contain("DisplacementX")
            .And.Contain("StepDirection.Right, StepDirection.Right").And.Contain("false)"));
        Assert.That(files["movement.tsv"], Does.Contain("4\t0\t0\t2\t1\t2\tSkippedPair"));
        Assert.That(files["Gameplay/README.txt"], Does.Contain("return actor.X").And.Contain("return proposedX"));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    [Test]
    public void later_indirect_input_difference_should_not_hide_the_earliest_response_or_a_tie()
    {
        // Arrange
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });
        var later = new InputResponse("Down", 0x311, 5, 2, "different", 0, 32, null, null);
        map.Responses.Add(later);

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);
        map.Responses.Add(later with { Button = "Right", Address = 0x301, First = 2 });
        var tied = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(files["Gameplay/Views.cs"], Does.Contain("RespondedFirstToP1 => Index == 0"));
        Assert.That(files["Gameplay/README.txt"], Does.Contain("slot 1").And.Contain("frame 5"));
        Assert.That(tied["Gameplay/Views.cs"], Does.Not.Contain("RespondedFirstToP1"));
    }

    [Test]
    public void skipped_pair_should_remain_observable_with_later_unexplained_branches()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 01 85 41 85 52 a2 03 a0 00
            86 15 20 2a 80 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 e8
            a9 02 8d 14 40 4c 27 80
            bd 00 03 18 69 01 85 30 bd 10 03 85 31
            b5 40 d0 0d a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            a6 15 e0 02 90 01 ea 60
            """);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("return false;").And.Contain("return true;"));
        Assert.That(files["movement.tsv"], Does.Contain("SkippedPair").And.Contain("unsupported"));
    }

    [Test]
    public void direction_table_should_distinguish_p1_request_heading_and_committed_displacement()
    {
        // Arrange
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map);

        // Assert
        Assert.That(files["Gameplay/Views.cs"], Does.Contain("RespondedFirstToP1 => Index == 0")
            .And.Contain("Heading").And.Contain("StepDirection.Right").And.Contain("StepDirection.Down"));
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("P1Request").And.Contain("ProposedX")
            .And.Contain("Committed").And.Contain("StepDirection.Right"));
        Assert.That(files["Gameplay/README.txt"], Does.Contain("Right").And.Contain("frame 2"));
        var hook = new SourceCompiler().CompileHook(files, files["Gameplay/Rule.cs"].Replace("return proposedX;",
            "if (actor.RespondedFirstToP1 && actor.Heading == StepDirection.Right) { return actor.X; } return proposedX;"));
        var ram = new byte[2048];
        ram[0x320] = 2;
        byte[] registers = [1, 0, 0];
        hook(4, 0x8068, 0x68, ram, registers);
        Assert.That(registers[0], Is.Zero);
        registers[0] = 1;
        ram[0x15] = registers[1] = 1;
        ram[0x321] = 2;
        hook(4, 0x8068, 0x68, ram, registers);
        Assert.That(registers[0], Is.EqualTo(1));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    [Test]
    public void private_actor_names_should_follow_live_fields_across_decisions_and_mod_code()
    {
        // Arrange
        var names = new Dictionary<string, string>
        {
            ["Actor_0300_0310"] = "Mover",
            ["Actor_0300_0310.X"] = "Column",
            ["Actor_0300_0310.Y"] = "Row",
            ["CommitX_00068_8068"] = "AllowColumn"
        };
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map, names);

        // Assert
        Assert.That(files["Gameplay/Views.cs"], Does.Contain("struct Mover").And.Contain("byte Column").And.Contain("byte Row"));
        Assert.That(files["Gameplay/Rule.cs"], Does.Contain("AllowColumn(int frame, Mover actor"));
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("actor.Column").And.Contain("actor.Row"));
        Assert.That(files["Gameplay/Adapter.cs"], Does.Contain("new Mover(").And.Contain("AllowColumn("));
        Assert.That(files["drawing.tsv"], Does.Contain("Mover"));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    private NromCartridge DirectionTable(string gate = "b5 40", string initialize = "a2 01 a9 00 85 16")
    {
        return Cartridge($"""
            a9 80 8d 00 20 4c 05 80
            a9 01 8d 16 40 a9 00 8d 16 40 a0 08 ad 16 40 0a 88 d0 f9 29 02 8d 20 03 {initialize}
            86 15 20 48 80 a4 16 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 84 16 ca 10 e4
            a9 02 8d 14 40 40
            bd 20 03 29 03 a8 b9 71 80 18 7d 00 03 85 30 b9 75 80 18 7d 10 03 85 31
            {gate} d0 0c a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            00 00 01 00 01 00 00 00
            """, 8);
    }

    [Test]
    public void unsupported_branch_after_a_veto_should_preserve_the_explanation_of_the_free_path()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 01 85 41 85 52 a2 03 a0 00
            86 15 20 2a 80 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 e8
            a9 02 8d 14 40 4c 27 80
            bd 00 03 18 69 01 85 30 bd 10 03 85 31
            b5 40 d0 0d a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            e0 02 90 01 ea 60
            """);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("if (check1 != 0)").And.Contain("return true;"));
        Assert.That(files["movement.tsv"], Does.Contain("unsupported"));
    }

    [Test]
    public void movement_should_keep_the_third_veto_and_leave_unseen_paths_unknown()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 01 85 41 85 52 a2 03 a0 00
            86 15 20 2a 80 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 e8
            a9 02 8d 14 40 4c 27 80
            bd 00 03 18 69 01 85 30 bd 10 03 85 31
            a5 60 d0 14 b5 50 d0 10 b5 40 d0 0c
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            """);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["movement.tsv"], Does.Contain("1\t1\t0\t0\t1\t0\tSkippedPair\t00,00,01")
            .And.Contain("1\t2\t0\t0\t1\t0\tSkippedPair\t00,01")
            .And.Contain("1\t3\t0\t0\t1\t0\tCommitted\t00,00,00"));
        Assert.That(files["Gameplay/Decisions.cs"], Does.Contain("check3 != 0").And.Contain("return null;"));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }

    [Test]
    public void object_view_should_keep_the_same_actor_across_load_update_and_draw()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 18 8d 00 03 a9 28 8d 02 03 a9 38 8d 10 03 a9 48 8d 12 03 a2 02 a0 00
            86 15 bd 00 03 85 30 bd 10 03 85 31 20 4f 80
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca ca 10 d1
            a9 02 8d 14 40 4c 4c 80 e6 30 60
            """);

        // Act
        var files = Trace(cartridge, 1);

        // Assert
        Assert.That(files["Gameplay/Views.cs"], Does.Contain("Actor_0300_0310"));
        Assert.That(files["drawing.tsv"], Does.Contain("Actor_0300_0310\t1\t2\t0\t41\t72")
            .And.Contain("Actor_0300_0310\t1\t0\t1\t25\t56").And.Not.Contain("Actor_0300_0310\t1\t1\t"));
        var hook = new SourceCompiler().CompileHook(files, files["Gameplay/Rule.cs"].Replace("return proposedX;",
            "return (byte)(actor.Index + actor.X + actor.Y + proposedX + proposedY);"));
        var ram = new byte[2048];
        ram[0x302] = 40;
        ram[0x312] = 72;
        ram[0x31] = 72;
        ram[0x15] = 2;
        byte[] registers = [41, 2, 0];
        hook(1, 0x802B, 0x2B, ram, registers);
        Assert.That(registers[0], Is.EqualTo(227));
        ram[0x302] = 5;
        registers[0] = 6;
        hook(2, 0x802B, 0x2B, ram, registers);
        Assert.That(registers[0], Is.EqualTo(157));
        Assert.That(new SourceCompiler().CheckFacts(files, cartridge), Is.Empty);
    }
}
