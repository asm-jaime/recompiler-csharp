using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void action_roster_should_follow_round_robin_selection_count_changes_and_slot_reuse_without_drawing_calls()
    {
        // Arrange
        var cartridge = ScheduledActions();
        var files = Trace(cartridge, 1, [0x8041, 0x8046]);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var roster = new ActionRoster(console);
                    var order = new ActionOrder();
                    record($"next {order.Next(2, 2)} {order.Next(2, 3)}");
                    var remaining = 0;
                    console.FrameStarting += (frame, ram, pads) => remaining = 3;
                    roster.Selected += entry =>
                    {
                        if (remaining-- > 0)
                        {
                            var saved = roster.Read(entry.Slot);
                            record($"{roster.Count} {entry.Slot} {entry.Position.X},{entry.Position.Y} {entry == saved}");
                        }
                    };
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        observe(console, events.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            ram[0x15] = 0;
            ram[0x401] = 0;
            ram[0x402] = 5;
            if (frame == 2)
            {
                ram[0x16] = 1;
                ram[0x401] = 12;
            }
            if (frame == 3)
            {
                ram[0x16] = 3;
                ram[0x402] = 29;
                ram[0x412] = 33;
                ram[0x403] = 42;
            }
        };
        var visits = new List<RuleVisit>();
        console.Cpu.RuleCompleted += visits.Add;

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "next 1 3",
            "2 1 0,0 True", "2 2 5,0 True", "2 1 1,0 True",
            "1 1 12,0 True", "1 1 11,0 True", "1 1 10,0 True",
            "3 1 0,0 True", "3 2 29,33 True", "3 3 42,0 True"
        }));
        Assert.That(visits.Any(visit => visit.Rule.EndsWith("ActionOrder.InRange")), Is.True);
        Assert.That(files["Rules/README.txt"], Does.Contain("ActionRoster.Selected"));
    }

    private Runtime.NromCartridge ScheduledActions() => Cartridge("""
        a9 01 85 10 a9 02 85 16 4c 5d 80 ea ea ea ea ea
        a6 30 a4 31 20 2a 80
        0a a8 b9 26 80 48 b9 25 80 48 60 ea ea ea
        40 80 45 80 ea
        86 40 84 41 a4 41 c4 11 f0 01 ea a4 40 c4 10 90 03 a9 00 60 a9 01 60
        c6 30 4c 4b 80 e6 30 4c 4b 80
        a6 15 a5 30 9d 00 04 a5 31 9d 10 04 20 6f 80 4c 5d 80
        e6 15 a6 16 e4 15 b0 04 a2 01 86 15 20 6f 80 4c 10 80
        a6 15 bd 00 04 85 30 bd 10 04 85 31 60
        """);

    [Test]
    public void controller_evidence_should_distinguish_a_single_actor_from_table_entries_and_the_other_position()
    {
        // Arrange
        var table = Cartridge("""
            a9 01 85 10 a6 15 bd 00 04 85 30 bd 10 04 85 31
            a6 30 a4 31 20 2a 80
            0a a8 b9 26 80 48 b9 25 80 48 60 ea ea ea
            40 80 45 80 ea
            86 40 84 41 a4 41 c4 11 f0 01 ea a4 40 c4 10 90 03 a9 00 60 a9 01 60
            c6 30 4c 4b 80 e6 30 4c 4b 80
            a6 15 a5 30 9d 00 04 a5 31 9d 10 04 4c 04 80
            """);
        string[] Read(NromCartridge cartridge, ushort[] entries, string name, string query, params int[] addresses)
        {
            var compilation = new NesPipeline().CompileGame(cartridge, entries);
            var map = new Discovery.ExecutionMap(cartridge, compilation.Instructions);
            map.Run(new SourceCompiler().Compile(compilation.Source), 4, []);
            map.Responses.Clear();
            for (var index = 0; index < addresses.Length; index++)
            {
                map.Responses.Add(new Discovery.InputResponse("Right", addresses[index], index + 1, 1, "different", 0, 128, null, null));
            }
            var files = new ProjectSource().Write(compilation, cartridge, map);
            CompileGameSources(files, $$"""
                using NesRecompiler.Runtime;
                using Recovered.{{name}};

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var evidence = new ControllerEvidence();
                        {{query}}
                        foreach (var probe in evidence.Probes)
                        {
                            record($"{probe.FirstChange} [{probe.Slot}]");
                        }
                    }
                }
                """, out var watch);
            var result = new List<string>();
            watch(DendyConsole.PowerOn(cartridge), result.Add);
            return result.ToArray();
        }

        // Act
        var single = Read(CellActor(), [], "CellActor_0040_0042",
            "record(evidence.ForActor(Button.Right).ToString());", 0x43, 0x41, 0x40);
        var choices = Read(table, [0x8041, 0x8046], "ChooseAction_00017_8017",
            "record(evidence.ForOther().ToString()); record(evidence.ForSlot(0).ToString());", 0x10, 0x400, 0x401);

        // Assert
        Assert.That(single, Is.EqualTo(new[] { "Earliest", "2 []" }));
        Assert.That(choices, Is.EqualTo(new[] { "Earliest", "Later", "1 []", "2 [0]" }));
    }

    [Test]
    public void returned_action_should_compare_live_entries_and_follow_the_selected_slot_to_save()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 01 85 10 a6 15 bd 00 04 85 30 bd 10 04 85 31
            a6 30 a4 31 20 2a 80
            0a a8 b9 26 80 48 b9 25 80 48 60 ea ea ea
            40 80 45 80 ea
            86 40 84 41 a4 41 c4 11 f0 01 ea a4 40 c4 10 90 03 a9 00 60 a9 01 60
            c6 30 4c 4b 80 e6 30 4c 4b 80
            a6 15 a5 30 9d 00 04 a5 31 9d 10 04 4c 04 80
            """);
        var files = Trace(cartridge, 1, [0x8041, 0x8046]);
        const string caller = """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var live = new LiveActions(console);
                    var rule = new ActionRule();
                    var count = 0;
                    live.Returned += decision =>
                    {
                        if (count < 2)
                        {
                            var entry = decision.Entry;
                            var other = decision.Other;
                            record($"{decision.Slot} {entry.X},{entry.Y} {other.X},{other.Y} {rule.TestX(entry.X, other.X)} {rule.TestY(entry.Y, other.Y)} {decision.Action}");
                        }
                    };
                    live.Saved += (decision, stored) =>
                    {
                        if (count++ < 2)
                        {
                            record($"save {decision.Slot} {decision.Action} {stored.X},{stored.Y}");
                        }
                    };
                }
            }
            """;
        List<string> Run()
        {
            var program = CompileGameSources(files, caller, out var observe);
            var console = DendyConsole.PowerOn(cartridge);
            var events = new List<string>();
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x15] = 2;
                ram[0x412] = 5;
            };
            console.RunFrame(program);
            return events;
        }

        // Act
        var original = Run();
        var source = "Rules/ChooseAction_00017_8017/ActionRule.cs";
        files[source] = files[source].Replace("entry < other", "entry > other");
        var edited = Run();

        // Assert
        Assert.That(original, Is.EqualTo(new[]
        {
            "2 0,5 1,0 True False IncreaseX", "save 2 IncreaseX 1,5",
            "2 1,5 1,0 False False DecreaseX", "save 2 DecreaseX 0,5"
        }));
        Assert.That(edited, Is.EqualTo(new[]
        {
            "2 0,5 1,0 False False DecreaseX", "save 2 DecreaseX 255,5",
            "2 255,5 1,0 True False IncreaseX", "save 2 IncreaseX 0,5"
        }));
    }
}
