using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void turn_alignment_should_share_bias_and_mask_per_axis_and_leave_reversals_untouched()
    {
        // Arrange
        var cartridge = TwoAxisTurn();
        var files = Trace(cartridge, 4);
        var loop = TurningActors();
        var guarded = Trace(loop, 4);
        const string path = "Rules/Actor_0300_0310/Movement.cs";
        files[path] = files[path].Replace("BiasX => 4", "BiasX => 5").Replace("MaskY => 248", "MaskY => 240");
        guarded[path] = guarded[path].Replace("BiasY => 4", "BiasY => 0").Replace("x + delta", "x + delta * 3");
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var movement = new Movement();
                    var actor = new Actor(0, Direction.Right, Direction.Up, new Position(19, 22));
                    record(movement.Turn(actor).Position.ToString());
                }
            }
            """, out var observe);
        var values = new List<string>();
        var console = DendyConsole.PowerOn(cartridge);
        var second = DendyConsole.PowerOn(loop);
        var secondProgram = CompileGameSources(guarded);
        var calls = new List<string>();
        console.Cpu.RuleCompleted += visit => calls.Add(visit.Rule.Split('.').Last());
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 3)
            {
                ram[0x340] = 1;
                ram[0x300] = 19;
                ram[0x310] = 22;
            }
        };

        // Act
        observe(console, values.Add);
        console.RunFrame(program);
        console.RunFrame(program);
        var turn = (console.Peek(0x300), console.Peek(0x310));
        console.RunFrame(program);
        second.RunFrame(secondProgram);
        second.RunFrame(secondProgram);

        // Assert
        Assert.That(turn, Is.EqualTo((25, 16)));
        Assert.That(values.Single(), Is.EqualTo("Position { X = 24, Y = 16 }"));
        Assert.That((console.Peek(0x300), console.Peek(0x310)), Is.EqualTo((18, 22)));
        Assert.That(calls.Where(name => name.StartsWith("Bias") || name.StartsWith("Mask")),
            Is.EqualTo(new[] { "BiasX", "MaskX", "BiasY", "MaskY" }));
        Assert.That((second.Peek(0x300), second.Peek(0x310)), Is.EqualTo((22, 16)));
    }

    [Test]
    public void timed_movement_should_share_axis_arithmetic_and_keep_carry_and_interior_resume_exact()
    {
        // Arrange
        var cartridge = TwoAxisTurn();
        var files = Trace(cartridge, 4);
        var baseline = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var original = CompileGameSources(files);
        (CpuState[] States, BusAccess[] Bus, RuleVisit[] Visits) Run(
            IRecompiledProgram game, byte x, byte direction, ushort entry = 0x807D, byte status = 0x24, int count = 11)
        {
            var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
            cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
            bus.Memory[0x301] = x;
            bus.Memory[0x311] = 128;
            bus.Memory[0x321] = direction;
            var machine = new RecompiledMachine(bus, new CpuState(entry, 0xFD, 1, 1, 0, status));
            var states = new List<CpuState>();
            var accesses = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            machine.BusAccessed += accesses.Add;
            machine.RuleCompleted += visits.Add;
            for (var index = 0; index < count; index++)
            {
                game.Step(machine);
                states.Add(machine.State);
            }
            return (states.ToArray(), accesses.ToArray(), visits.ToArray());
        }

        // Act
        var step = Run(original, 255, 3);

        // Assert
        Assert.That(step.Visits.Select(visit => visit.Rule), Is.EqualTo(new[]
        {
            "Actor_0300_0310.Movement.ProposeX", "Actor_0300_0310.Movement.ProposeY"
        }));
        foreach (var x in new byte[] { 0, 127, 128, 255 })
        {
            foreach (var direction in new byte[] { 0, 1, 2, 3 })
            {
                var expected = Run(baseline, x, direction);
                var actual = Run(original, x, direction);
                Assert.That(actual.States, Is.EqualTo(expected.States));
                Assert.That(actual.Bus, Is.EqualTo(expected.Bus));
            }
        }
        const string path = "Rules/Actor_0300_0310/Movement.cs";
        files[path] = files[path].Replace("x + delta", "x + 2 * delta");
        var edited = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var movement = new Movement();
                    record(movement.Propose(new Position(16, 24), Direction.Right).X.ToString());
                    record(movement.Propose(new Position(0, 24), Direction.Left).X.ToString());
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var values = new List<string>();
        observe(console, values.Add);
        console.RunFrame(edited);
        console.RunFrame(edited);
        Assert.That(values, Is.EqualTo(new[] { "18", "254" }));
        Assert.That((console.Peek(0x300), console.Peek(0x207)), Is.EqualTo((18, 18)));
        var resume = Run(edited, 255, 3, 0x8087, 0x25, 2);
        var reference = Run(baseline, 255, 3, 0x8087, 0x25, 2);
        Assert.That(resume.States, Is.EqualTo(reference.States));
        Assert.That(resume.Bus, Is.EqualTo(reference.Bus));
        Assert.That(resume.Visits.Single().Execution, Is.EqualTo("Live carry"));
    }

    [Test]
    public void live_attempt_should_report_turn_alignment_skipped_checks_and_actual_displacement_without_replaying_reads()
    {
        // Arrange
        var cartridge = TwoAxisTurn();
        var files = Trace(cartridge, 4);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actors = new LiveActors(console);
                    actors.Attempted += step =>
                    {
                        if (step.Result.Actor.Slot == 0)
                        {
                            record($"{step.Turned} {step.Aligned} [{step.FirstCheck},{step.SecondCheck}] {step.Veto} " +
                                $"{step.Proposal.Actor.Position.X}>{step.Proposal.Target.X} {step.DeltaX},{step.DeltaY}");
                        }
                    };
                }
            }
            """, out var observe);
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 2)
            {
                ram[0x40] = 128;
            }
            if (frame == 3)
            {
                ram[0x40] = 0;
                ram[0x50] = 7;
                ram[0x340] = 1;
                ram[0x300] = 0;
            }
            if (frame == 4)
            {
                ram[0x50] = 8;
            }
        };

        // Act
        observe(console, events.Add);
        for (var frame = 1; frame <= 4; frame++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "True True [128,] First 16>17 0,0",
            "True False [0,7] Second 0>255 0,0",
            "False False [0,8] None 0>255 -1,0"
        }));
        Assert.That(console.Peek(0x207), Is.EqualTo(255));
        Assert.That(files["Rules/README.txt"], Does.Contain("Attempted").And.Contain("FirstCheck"));
    }

    [Test]
    public void perpendicular_turn_should_align_before_veto_and_preserve_reversals()
    {
        // Arrange
        var cartridge = TwoAxisTurn();
        var files = Trace(cartridge, 4);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        var program = CompileGameSources(files, """
            using Recovered.Actor_0300_0310;
            using NesRecompiler.Runtime;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var movement = new Movement();
                    var actor = new Actor(0, Direction.Right, Direction.Up, new Position(19, 22));
                    var blocked = movement.Update(actor, 1, () => throw new System.Exception());
                    var reverse = actor with { Facing = Direction.Left };
                    var free = movement.Update(reverse, 0, () => 0);
                    record($"{blocked.Outcome} {blocked.Actor.Facing} {blocked.Actor.Position.X},{blocked.Actor.Position.Y}");
                    record($"{free.Outcome} {free.Actor.Facing} {free.Actor.Position.X},{free.Actor.Position.Y}");

                    var actors = new LiveActors(console);
                    actors.Selected += current =>
                    {
                        if (current.Slot == 0)
                        {
                            record($"{current.Request} from {current.Facing} {current.Position.X},{current.Position.Y}");
                        }
                    };
                    actors.Proposed += step =>
                    {
                        if (step.Actor.Slot == 0)
                        {
                            record($"try {step.Actor.Position.X},{step.Actor.Position.Y} -> {step.Target.X},{step.Target.Y}");
                        }
                    };
                    actors.Finished += (result, veto) =>
                    {
                        if (result.Actor.Slot == 0)
                        {
                            record($"{result.Outcome} {veto} {result.Actor.Position.X},{result.Actor.Position.Y}");
                        }
                    };
                }
            }
            """, out var observe);
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 2)
            {
                ram[0x40] = 1;
            }
            if (frame == 3)
            {
                ram[0x40] = 0;
                ram[0x50] = 7;
                ram[0x340] = 1;
                ram[0x300] = 17;
            }
            if (frame == 4)
            {
                ram[0x50] = 0;
            }
        };

        // Act
        observe(console, events.Add);
        for (var index = 0; index < 4; index++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "Blocked Right 16,24", "Committed Right 20,22",
            "Right from Up 19,22", "try 16,24 -> 17,24", "Blocked First 16,24",
            "Left from Right 17,24", "try 17,24 -> 16,24", "Blocked Second 17,24",
            "Left from Left 17,24", "try 17,24 -> 16,24", "Committed None 16,24"
        }));
        Assert.That(console.Peek(0x207), Is.EqualTo(16));
    }

    private NromCartridge TwoAxisTurn()
    {
        return Cartridge("""
            a9 20 85 40 85 50
            a9 13 8d 00 03 a9 16 8d 10 03 a9 03 8d 40 03 a9 02 8d 41 03
            a9 80 8d 00 20 4c 1f 80
            a2 01 a0 00
            86 15 bd 40 03 85 16 20 50 80 84 17 20 7d 80 a4 17
            bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 dc a9 02 8d 14 40 40
            bd 20 03 29 03 c5 16 f0 1c 49 02 c5 16 f0 16
            bd 00 03 18 69 04 29 f8 9d 00 03 bd 10 03 18 69 04 29 f8 9d 10 03
            a5 16 09 40 9d 20 03 60
            bd 20 03 29 03 a8 b9 b6 80 18 7d 00 03 85 30 b9 ba 80 18 7d 10 03 85 31
            b5 40 30 1c f0 04 c9 20 90 16 b5 50 30 12 f0 04 c9 08 90 0c
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            00 ff 00 01 ff 00 01 00
            """, 0x22);
    }
}
