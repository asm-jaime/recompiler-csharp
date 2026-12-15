using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private NromCartridge CellPoses()
    {
        var bytes = CellActor().ProgramRom.Span[..0x380].ToArray();
        void Extend(int call, int start, int end, int destination, string tail)
        {
            var body = bytes[start..end];
            var jump = Array.IndexOf(body, (byte)0x4c);
            var extra = Convert.FromHexString(tail.Replace(" ", ""));
            body[jump + 1] = (byte)(destination + body.Length);
            body[jump + 2] = 0x82;
            body.CopyTo(bytes, 0x200 + destination);
            extra.CopyTo(bytes, 0x200 + destination + body.Length);
            bytes[0x200 + destination + body.Length + extra.Length] = 0x60;
            bytes[call + 1] = (byte)destination;
            bytes[call + 2] = 0x82;
        }
        Extend(0x19, 0x9e, 0xbf, 0, "a9 03 a0 05 4c 00 83");
        Extend(0x21, 0x62, 0x7f, 0x40, "a9 00 85 45 a9 00 a0 02 4c 00 83");
        Extend(0x29, 0x40, 0x61, 0x80, "a9 20 85 45 a9 00 a0 02 4c 00 83");
        Extend(0x31, 0x80, 0x9d, 0xc0, "a9 06 a0 08 4c 00 83");
        Convert.FromHexString("E644C5449003854460C444900160854460").CopyTo(bytes, 0x300);
        Convert.FromHexString("A644BD4083A00420F88060").CopyTo(bytes, 0x120);
        Convert.FromHexString("4C2081").CopyTo(bytes, 0xf2);
        return Cartridge(Convert.ToHexString(bytes), 0x12);
    }

    [Test]
    public void scalar_facing_should_follow_saved_animation_ranges_and_horizontal_variants_even_when_a_request_is_blocked()
    {
        // Arrange
        var cartridge = CellPoses();
        var files = Trace(cartridge, 4);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.CellActor_0040_0042;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actor = new LiveActor(console);
                    actor.Finished += step => record($"{step.Request} {step.Outcome} {actor.Pose.Facing}");
                    actor.Drawn += copy => record($"draw {actor.Pose.Facing}");
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        observe(console, events.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            ram[0x10] = frame switch { 2 => 2, 3 or 6 => 1, 4 => 4, 5 => 8, _ => 0 };
            if (frame == 3)
            {
                ram[0x41] = 4;
                ram[0x11] = 1;
            }
            if (frame == 4)
            {
                ram[0x11] = 0;
            }
            if (frame == 7)
            {
                ram[0x44] = 12;
            }
        };

        // Act
        for (var frame = 1; frame <= 7; frame++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "Right Committed Right", "draw Right", "Left Blocked Left", "draw Left",
            "Down Committed Down", "draw Down", "Up Committed Up", "draw Up",
            "Left Committed Left", "draw Left", "draw Unknown"
        }));
        Assert.That(files["Rules/README.txt"], Does.Contain("LiveActor.Pose"));
        var basic = Trace(CellActor(), 4);
        Assert.That(basic.Keys.Any(path => path.EndsWith("/Pose.cs")), Is.False);
    }

    [Test]
    public void scalar_input_should_expose_idle_and_run_all_requested_directions_in_dispatch_order()
    {
        // Arrange
        var cartridge = CellActor();
        var files = Trace(cartridge, 4);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.CellActor_0040_0042;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actor = new LiveActor(console);
                    var movement = new Movement();
                    actor.Selected += (position, requests) =>
                    {
                        record($"selected {requests.Idle} {requests.Right} {requests.Down}");
                        var steps = movement.Run(position, requests, (at, direction) =>
                        {
                            record($"check {direction} {at.X},{at.Y}");
                            return false;
                        });
                        foreach (var step in steps)
                        {
                            record($"rule {step.Request} {step.Outcome} {step.After.X},{step.After.Y}");
                        }
                    };
                    actor.Finished += step => record($"live {step.Request} {step.Outcome} {step.After.X},{step.After.Y}");
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        observe(console, events.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 2)
            {
                ram[0x10] = 128;
            }
            if (frame == 3)
            {
                ram[0x10] = 6;
                ram[0x40] = 3;
                ram[0x41] = 7;
                ram[0x43] = 6;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "selected True False False", "rule None Idle 4,4",
            "selected False True True", "check Down 31,6", "check Right 30,7",
            "rule Down Committed 30,7", "rule Right Committed 31,6",
            "live Down Committed 30,7", "live Right Committed 31,6"
        }));
        Assert.That(files["Rules/README.txt"], Does.Contain("LiveActor.Selected").And.Contain("Movement.Run"));
    }

    [Test]
    public void scalar_movement_should_follow_cell_offsets_veto_and_carry_in_both_axes()
    {
        // Arrange
        var cartridge = CellActor();
        var files = Trace(cartridge, 4);
        const string caller = """
            using NesRecompiler.Runtime;
            using Recovered.CellActor_0040_0042;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actor = new LiveActor(console);
                    var movement = new Movement();
                    actor.Finished += step =>
                    {
                        var expected = movement.Update(step.Before, step.Request, () => step.Blocked);
                        if (expected != step)
                        {
                            throw new System.Exception($"Expected {expected}, observed {step}");
                        }
                        record($"{step.Request} {step.Before.X},{step.Before.Y} {step.Outcome} {step.After.X},{step.After.Y}");
                    };
                    var start = new Position(1, 1, 0, 4);
                    record(movement.Update(start, Direction.Right, () => throw new System.Exception()).Outcome.ToString());
                    record(movement.Update(start, Direction.None, () => throw new System.Exception()).Outcome.ToString());
                }
            }
            """;
        string[] Run()
        {
            var program = CompileGameSources(files, caller, out var observe);
            var console = DendyConsole.PowerOn(cartridge);
            var events = new List<string>();
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                if (frame == 2)
                {
                    ram[0x10] = 2;
                    ram[0x40] = 3;
                    ram[0x41] = 7;
                    ram[0x43] = 6;
                }
                if (frame == 3)
                {
                    ram[0x10] = 4;
                    ram[0x11] = 1;
                }
                if (frame == 4)
                {
                    ram[0x10] = 1;
                    ram[0x11] = 0;
                }
                if (frame == 5)
                {
                    ram[0x10] = 8;
                    ram[0x43] = 0;
                }
            };
            for (var frame = 1; frame <= 5; frame++)
            {
                console.RunFrame(program);
            }
            events.Add($"draw {console.Peek(0x207)},{console.Peek(0x204)}");
            return events.ToArray();
        }

        // Act
        var original = Run();
        var rules = "Rules/CellActor_0040_0042/Movement.cs";
        files[rules] = files[rules].Replace("=> !blocked;", "=> false;");
        var restricted = Run();

        // Assert
        Assert.That(original, Is.EqualTo(new[]
        {
            "Committed", "Idle", "Right 31,6 Committed 32,5", "Down 32,5 Blocked 32,5",
            "Left 32,5 Committed 31,4", "Up 31,0 Committed 30,2047", "draw 30,255"
        }));
        Assert.That(restricted, Is.EqualTo(new[]
        {
            "Committed", "Idle", "Right 31,6 Blocked 31,6", "Down 31,6 Blocked 31,6",
            "Left 31,6 Committed 30,6", "Up 30,0 Blocked 30,0", "draw 30,0"
        }));
    }

    [Test]
    public void scalar_drawing_should_follow_each_sprite_until_the_outer_call_returns()
    {
        // Arrange
        var code = CellActor().ProgramRom.Span[..0x160].ToArray();
        Convert.FromHexString("204081").CopyTo(code, 0x34);
        Convert.FromHexString("A004200081A00CE62120008160").CopyTo(code, 0xF2);
        Convert.FromHexString("A522990002A521990302A522186908990402A52199070260").CopyTo(code, 0x100);
        Convert.FromHexString("20DE80A9998521A01420008160").CopyTo(code, 0x140);
        var cartridge = Cartridge(Convert.ToHexString(code), 0x12);
        var files = Trace(cartridge, 4);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.CellActor_0040_0042;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actor = new LiveActor(console);
                    actor.Drawn += copy => record($"{copy.Position.X},{copy.Position.Y} {copy.Sprite} {copy.ScreenX},{copy.ScreenY}");
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var copies = new List<string>();
        observe(console, copies.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 2)
            {
                ram[0x10] = 0;
                ram[0x40] = 33;
                ram[0x42] = 2;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(console.Peek(0x217), Is.EqualTo(0x99));
        Assert.That(copies, Is.EqualTo(new[]
        {
            "268,20 1 12,20", "268,20 2 12,28", "268,20 3 13,20", "268,20 4 13,28"
        }));
    }

    private NromCartridge CellActor()
    {
        return Cartridge("""
            a9 0f 85 10 a9 04 85 41 85 43 a9 80 8d 00 20 4c 0f 80
            a5 10 aa 29 04 f0 03 20 9e 80 8a 29 01 f0 03 20 62 80
            8a 29 02 f0 03 20 40 80 8a 29 08 f0 03 20 80 80
            20 de 80 a9 02 8d 14 40 40 a5 11 60
            a5 41 c9 04 b0 05 e6 41 4c 61 80
            20 3d 80 d0 11 20 cf 80 e6 41 a5 41 c9 08 d0 06 a9 00 85 41 e6 40 60
            a5 41 c9 05 90 05 c6 41 4c 7f 80
            20 3d 80 d0 0d 20 cf 80 c6 41 10 06 a9 07 85 41 c6 40 60
            a5 43 c9 05 90 05 c6 43 4c 9d 80
            20 3d 80 d0 0d 20 c0 80 c6 43 10 06 a9 07 85 43 c6 42 60
            a5 43 c9 04 b0 05 e6 43 4c bf 80
            20 3d 80 d0 11 20 c0 80 e6 43 a5 43 c9 08 d0 06 a9 00 85 43 e6 42 60
            a5 41 c9 04 90 05 f0 06 c6 41 60 e6 41 60 60
            a5 43 c9 04 90 05 f0 06 c6 43 60 e6 43 60 60
            a5 40 0a 0a 0a 18 65 41 85 21 a5 42 0a 0a 0a 18 65 43 85 22
            a0 04 20 f8 80 60 a5 22 99 00 02 a5 21 99 03 02 60
            """, 0x12);
    }
}
