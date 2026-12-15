using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private Runtime.NromCartridge FineActions()
    {
        var bytes = ScheduledActions().ProgramRom.Span[..0x140].ToArray();
        void Put(int offset, string hex)
        {
            Convert.FromHexString(hex.Replace(" ", "")).CopyTo(bytes, offset);
        }
        Put(0, "a9 32 85 10 a9 02 85 16 a9 64 8d 02 04 4c 5d 80");
        Put(0x41, "4c a0 80");
        Put(0x46, "4c c0 80");
        Put(0x4b, "4c 00 81");
        Put(0x7b, "bd 20 04 85 37 bd 30 04 85 35 60");
        Put(0xa0, "a9 ff 85 35 c6 37 10 06 c6 30 a9 07 85 37 4c 4b 80");
        Put(0xc0, "a9 01 85 35 e6 37 a5 37 c9 07 90 06 e6 30 a9 00 85 37 4c 4b 80");
        Put(0x100, "a6 15 a5 30 9d 00 04 a5 31 9d 10 04 a5 37 9d 20 04 a5 35 9d 30 04 4c 5d 80");
        return Cartridge(Convert.ToHexString(bytes));
    }

    private Runtime.NromCartridge AlignedActions()
    {
        var bytes = FineActions().ProgramRom.Span[..0x200].ToArray();
        void Put(int offset, string hex)
        {
            Convert.FromHexString(hex.Replace(" ", "")).CopyTo(bytes, offset);
        }
        Put(0x04, "a9 03");
        Put(0x0d, "4c 60 81");
        Put(0x14, "20 20 81");
        Put(0x29, "df 80");
        Put(0x41, "4c 90 80");
        Put(0x46, "4c 96 80");
        Put(0x85, "bd 40 04 85 38 60");
        Put(0x90, "20 a0 81 4c a0 80 20 a0 81 4c c0 80");
        Put(0xe0, "20 80 81 e6 38 a5 38 c9 07 90 06 e6 31 a9 00 85 38 4c 4b 80");
        Put(0x116, "a5 38 9d 40 04 4c 5d 80");
        Put(0x120, "86 40 84 41 a4 41 c4 11 f0 03 a9 02 60 a4 40 c4 10 90 03 a9 00 60 a9 01 60");
        Put(0x160, "a9 09 8d 13 04 4c 5d 80");
        Put(0x180, "a5 37 c9 03 90 07 f0 0a c6 37 4c 92 81 e6 37 4c 92 81 60");
        Put(0x1a0, "a5 38 c9 03 90 07 f0 0a c6 38 4c b2 81 e6 38 4c b2 81 60");
        return Cartridge(Convert.ToHexString(bytes));
    }

    private Runtime.NromCartridge CheckedActions()
    {
        var bytes = AlignedActions().ProgramRom.Span[..0x280].ToArray();
        void Put(int offset, string hex)
        {
            Convert.FromHexString(hex.Replace(" ", "")).CopyTo(bytes, offset);
        }
        Put(0x41, "4c 00 82");
        Put(0x46, "4c 40 82");
        Put(0x200, "a6 37 e0 04 b0 1c a4 30 f0 15 88 b1 26 c9 08 f0 0e c9 02 f0 0a c9 01 f0 06 b1 28 c9 05 d0 03 4c 00 81 20 a0 81 4c a0 80");
        Put(0x240, "a6 37 e0 03 90 1e a4 30 c0 1b f0 15 c8 b1 26 c9 08 f0 0e c9 02 f0 0a c9 01 f0 06 b1 28 c9 05 d0 03 4c 00 81 20 a0 81 4c c0 80");
        return Cartridge(Convert.ToHexString(bytes));
    }

    [Test]
    public void returned_movement_should_separate_the_proposed_step_from_vetoes_commits_and_missing_permission()
    {
        // Arrange
        var cartridge = CheckedActions();
        var compilation = new NesPipeline().CompileGame(cartridge, [0x8041, 0x8046, 0x80e0]);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 1, []);
        var files = new ProjectSource().Write(compilation, cartridge, map, includeModTemplate: true);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var movement = new ActionMovement();
                    var position = new ActionPosition(new Position(1, 2), 6, 1, HorizontalFacing.DecreaseX);
                    byte Unexpected() => throw new System.InvalidOperationException();
                    var missing = movement.Evaluate(position, ActionKind.IncreaseY, Unexpected, Unexpected);
                    record($"{missing.Veto} {missing.Result.HasValue} {missing.Proposal.OffsetY}");
                    var live = new LiveActions(console);
                    var pending = true;
                    live.Moved += motion =>
                    {
                        if (!pending)
                        {
                            return;
                        }
                        pending = false;
                        var order = "";
                        var attempt = movement.Evaluate(motion.Before, motion.Decision.Action,
                            () => { order += "A"; return motion.FirstCheck ?? Unexpected(); },
                            () => { order += "B"; return motion.SecondCheck ?? Unexpected(); });
                        record($"{attempt.Proposal.Cell.X}+{attempt.Proposal.OffsetX} {attempt.Veto} {order} {attempt.Result == motion.After}");
                    };
                }
            }
            """, out var observe);
        var events = new List<string>();

        // Act
        foreach (var (first, second) in new[] { (8, 5), (0, 5), (0, 6) })
        {
            var console = DendyConsole.PowerOn(cartridge);
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x27] = 5;
                ram[0x29] = 6;
                ram[0x421] = 6;
                ram[0x501] = (byte)first;
                ram[0x601] = (byte)second;
            };
            console.RunFrame(program);
        }

        // Assert
        Assert.That(events.Chunk(2).Select(pair => pair[0]), Is.All.EqualTo("Unknown False 2"));
        Assert.That(events.Chunk(2).Select(pair => pair[1]), Is.EqualTo(new[]
        {
            "1+0 First A True", "1+0 Second AB True", "1+0 None AB True"
        }));
        Assert.That(files["map.txt"], Does.Contain("ActionMovement.Evaluate"));
    }

    [Test]
    public void action_checks_should_follow_a_selected_row_and_skip_the_column_read_at_the_vertical_edge()
    {
        // Arrange
        var bytes = CheckedActions().ProgramRom.Span[..0x300].ToArray();
        void Put(int offset, string hex)
        {
            Convert.FromHexString(hex.Replace(" ", "")).CopyTo(bytes, offset);
        }
        Put(0xe0, "4c 80 82");
        Put(0x280, "a4 38 c0 03 90 1d a4 31 c0 0d b0 14 c8 20 c0 82 a4 30 b1 26 c9 02 f0 08 c9 08 f0 04 c9 01 d0 03 4c 00 81 20 80 81 4c e3 80");
        Put(0x2c0, "b9 00 05 85 26 b9 20 05 85 27 60");
        var cartridge = Cartridge(Convert.ToHexString(bytes));
        var files = Trace(cartridge, 1, [0x8041, 0x8046, 0x80e0]);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var checks = new ActionChecks();
                    var live = new LiveActions(console);
                    live.Moved += move =>
                    {
                        if (move.Decision.Action == ActionKind.IncreaseY)
                        {
                            var before = move.Before;
                            var expected = checks.CheckIncreaseY(before.Cell.Y, before.OffsetY.Value,
                                () => move.FirstCheck ?? throw new System.InvalidOperationException());
                            record($"{expected} {move.Veto} [{move.FirstCheck},{move.SecondCheck}] {move.After.Cell.Y}+{move.After.OffsetY}");
                        }
                    };
                }
            }
            """, out var observe);
        List<string> Run(int row, int value)
        {
            var console = DendyConsole.PowerOn(cartridge);
            var events = new List<string>();
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x403] = 5;
                ram[0x443] = 6;
                ram[0x520 + row + 1] = 6;
                ram[0x605] = (byte)value;
            };
            console.BeforeInstruction(0x165, (frame, pc, offset, ram, registers) => ram[0x413] = (byte)row);
            console.BeforeInstruction(0x2c0, (frame, pc, offset, ram, registers) => events.Add("row"));
            console.RunFrame(program);
            return events;
        }

        // Act
        var blocked = Run(9, 1);
        var passed = Run(9, 3);
        var edge = Run(13, 3);

        // Assert
        Assert.That(blocked.Take(2), Is.EqualTo(new[] { "row", "First First [1,] 9+6" }));
        Assert.That(passed.Take(2), Is.EqualTo(new[] { "row", "None None [3,] 10+0" }));
        Assert.That(edge.First(), Is.EqualTo("Boundary Boundary [,] 13+6"));
        Assert.That(edge, Does.Not.Contain("row"));
    }

    [Test]
    public void action_checks_should_explain_boundaries_and_ordered_neighbor_vetoes_without_reading_skipped_fields()
    {
        // Arrange
        var cartridge = CheckedActions();
        var files = Trace(cartridge, 1, [0x8041, 0x8046, 0x80e0]);
        List<string> Run()
        {
            var program = CompileGameSources(files, """
                using NesRecompiler.Runtime;
                using Recovered.ChooseAction_00017_8017;

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var checks = new ActionChecks();
                        byte Unexpected() => throw new System.InvalidOperationException();
                        record($"{checks.CheckDecreaseX(0, 3, Unexpected, Unexpected)} {checks.CheckDecreaseX(0, 4, Unexpected, Unexpected)}");
                        var live = new LiveActions(console);
                        var first = true;
                        live.Moved += move =>
                        {
                            if (first)
                            {
                                first = false;
                                var before = move.Before;
                                var expected = checks.CheckIncreaseX(before.Cell.X, before.OffsetX,
                                    () => move.FirstCheck ?? Unexpected(), () => move.SecondCheck ?? Unexpected());
                                record($"{expected} {move.Veto} [{move.FirstCheck},{move.SecondCheck}] {move.After.OffsetX}");
                            }
                        };
                    }
                }
                """, out var observe);
            var events = new List<string>();
            foreach (var (x, offset, first, second) in new[] { (27, 3, 8, 5), (0, 2, 8, 5), (0, 3, 8, 5), (0, 3, 0, 5), (0, 3, 0, 6) })
            {
                var console = DendyConsole.PowerOn(cartridge);
                observe(console, events.Add);
                console.FrameStarting += (frame, ram, pads) =>
                {
                    ram[0x27] = 5;
                    ram[0x29] = 6;
                    ram[0x401] = (byte)x;
                    ram[0x421] = (byte)offset;
                    ram[0x501 + x] = (byte)first;
                    ram[0x601 + x] = (byte)second;
                };
                console.RunFrame(program);
            }
            return events;
        }

        // Act
        var original = Run();
        const string path = "Rules/ChooseAction_00017_8017/ActionChecks.cs";
        files[path] = files[path].Replace("value == 8", "value == 9");
        var edited = Run();

        // Assert
        Assert.That(original.Chunk(2).Select(pair => pair[0]), Is.All.EqualTo("Boundary None"));
        Assert.That(original.Chunk(2).Select(pair => pair[1]), Is.EqualTo(new[]
        {
            "Boundary Boundary [,] 3", "None None [,] 3", "First First [8,] 3",
            "Second Second [0,5] 3", "None None [0,6] 4"
        }));
        Assert.That(edited[5], Is.EqualTo("Second Second [8,5] 3"));
    }

    [Test]
    public void accepted_actions_should_align_the_other_axis_before_stepping_and_preserve_facing_on_vertical_moves()
    {
        // Arrange
        var cartridge = AlignedActions();
        var files = Trace(cartridge, 1, [0x8041, 0x8046, 0x80e0]);
        List<string> Run()
        {
            var program = CompileGameSources(files, """
                using NesRecompiler.Runtime;
                using Recovered.ChooseAction_00017_8017;

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var step = new ActionStep();
                        var live = new LiveActions(console);
                        live.Moved += move =>
                        {
                            var expected = step.Update(move.Before, move.Decision.Action);
                            var actual = move.After;
                            record($"{move.Decision.Action} {expected == actual} {actual.Cell.X},{actual.Cell.Y} {actual.OffsetX},{actual.OffsetY} {actual.Facing}");
                        };
                    }
                }
                """, out var observe);
            var console = DendyConsole.PowerOn(cartridge);
            var events = new List<string>();
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x441] = 3;
                ram[0x442] = 6;
                ram[0x423] = 2;
                ram[0x443] = 6;
                ram[0x433] = 255;
            };
            console.RunFrame(program);
            return events;
        }

        // Act
        var original = Run();
        const string path = "Rules/ChooseAction_00017_8017/ActionStep.cs";
        files[path] = files[path].Replace("CenterY => 3", "CenterY => 4");
        var edited = Run();

        // Assert
        Assert.That(original.Take(3), Is.EqualTo(new[]
        {
            "IncreaseX True 0,0 1,3 IncreaseX",
            "DecreaseX True 99,0 7,5 DecreaseX",
            "IncreaseY True 0,10 3,0 DecreaseX"
        }));
        Assert.That(edited.First(), Is.EqualTo("IncreaseX True 0,0 1,4 IncreaseX"));
        Assert.That(edited.Skip(1).Take(2), Is.EqualTo(original.Skip(1).Take(2)));
    }

    [Test]
    public void action_steps_should_use_the_same_cell_crossing_tests_in_plain_csharp_and_at_the_timed_branches()
    {
        // Arrange
        var cartridge = FineActions();
        var compilation = new NesPipeline().CompileGame(cartridge, [0x8041, 0x8046]);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 1, []);
        var files = new ProjectSource().Write(compilation, cartridge, map, includeModTemplate: true);
        List<string> Run()
        {
            var program = CompileGameSources(files, """
                using NesRecompiler.Runtime;
                using Recovered.ChooseAction_00017_8017;

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var step = new ActionStep();
                        var right = step.IncreaseX(0, 5);
                        var left = step.DecreaseX(100, 1);
                        var wrap = step.DecreaseX(0, 0);
                        record($"{right.Cell}+{right.Offset} {left.Cell}+{left.Offset} {wrap.Cell}+{wrap.Offset}");
                        var live = new LiveActions(console);
                        live.Moved += move => record($"{move.After.Cell.X}+{move.After.OffsetX}");
                    }
                }
                """, out var observe);
            var console = DendyConsole.PowerOn(cartridge);
            var events = new List<string>();
            var calls = new HashSet<string>();
            console.Cpu.RuleCompleted += visit => calls.Add(visit.Rule.Split('.').Last());
            observe(console, events.Add);
            console.FrameStarting += (frame, ram, pads) =>
            {
                ram[0x421] = 5;
                ram[0x422] = 1;
            };
            console.RunFrame(program);
            Assert.That(calls, Does.Contain("StayOnIncreaseX"));
            Assert.That(calls, Does.Contain("StayOnDecreaseX"));
            return events;
        }

        // Act
        var original = Run();
        const string path = "Rules/ChooseAction_00017_8017/ActionStep.cs";
        files[path] = files[path].Replace("nextOffset < 7", "nextOffset < 6")
            .Replace("nextOffset < 128", "nextOffset is > 0 and < 128");
        var edited = Run();

        // Assert
        Assert.That(original.Take(3), Is.EqualTo(new[] { "0+6 100+0 255+7", "0+6", "100+0" }));
        Assert.That(edited.Take(3), Is.EqualTo(new[] { "1+0 99+7 255+7", "1+0", "99+7" }));
        Assert.That(files["map.txt"], Does.Contain("ActionStep.cs"));
    }

    [Test]
    public void returned_actions_should_track_fine_offsets_facing_and_cell_crossings_through_the_final_save()
    {
        // Arrange
        var cartridge = FineActions();
        var files = Trace(cartridge, 1, [0x8041, 0x8046]);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actions = new LiveActions(console);
                    actions.Moved += move =>
                    {
                        var from = move.Before;
                        var to = move.After;
                        record($"{move.Decision.Slot} {from.Cell.X}+{from.OffsetX} {from.Facing} {to.Cell.X}+{to.OffsetX} {to.Facing} {move.CrossedCell} {to.OffsetY.HasValue}");
                    };
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        observe(console, events.Add);
        console.FrameStarting += (frame, ram, pads) => ram[0x421] = 5;

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(events.Take(4), Is.EqualTo(new[]
        {
            "1 0+5 Unknown 0+6 IncreaseX False False",
            "2 100+0 Unknown 99+7 DecreaseX True False",
            "1 0+6 IncreaseX 1+0 IncreaseX True False",
            "2 99+7 DecreaseX 99+6 DecreaseX False False"
        }));
        Assert.That(files["Rules/README.txt"], Does.Contain("LiveActions.Moved"));
        var simple = Trace(ScheduledActions(), 1, [0x8041, 0x8046]);
        Assert.That(simple.Keys.Any(key => key.EndsWith("/ActionMotion.cs")), Is.False);
    }

    [Test]
    public void completed_store_should_notify_observers_before_the_frame_ends_and_before_the_next_hook()
    {
        // Arrange
        var cartridge = Cartridge("a9 01 ea 8d 00 02 4c 03 80");
        var game = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        var writes = 0;
        console.Cpu.BusAccessed += access =>
        {
            if (access.Kind == Runtime.BusAccessKind.Write && access.Address == 0x200)
            {
                writes++;
            }
        };
        console.BeforeInstruction(3, (frame, pc, offset, ram, registers) => registers[0] = 9);
        console.AfterInstruction(3, (frame, pc, offset, ram, state) =>
            events.Add($"{frame} {pc:X4} {state.ProgramCounter:X4} {ram[0x200]} {console.Cycles}"));
        console.AfterInstruction(3, (frame, pc, offset, ram, state) => events.Add("second"));
        console.BeforeInstruction(6, (frame, pc, offset, ram, registers) => ram[0x200] = 12);

        // Act
        console.RunFrame(game);

        // Assert
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8006));
        Assert.That(events.Count, Is.EqualTo(2 * writes));
        Assert.That(events.TakeLast(2), Is.EqualTo(new[] { "1 8003 8006 9 27392", "second" }));
        Assert.That(console.Peek(0x200), Is.EqualTo(9));
    }

    [Test]
    public void action_drawing_should_link_restored_entries_to_each_sprite_and_release_the_shared_helper_on_return()
    {
        // Arrange
        var bytes = ScheduledActions().ProgramRom.Span[..0x100].ToArray();
        void Put(int offset, string hex)
        {
            Convert.FromHexString(hex.Replace(" ", "")).CopyTo(bytes, offset);
        }
        Put(0x57, "20 80 80");
        Put(0x80, "20 6f 80 20 a0 80 a0 f0 20 c0 80 a9 02 8d 14 40 60");
        Put(0xa0, "a5 30 0a 0a 0a 0a 85 18 a5 31 0a 0a 0a 0a 85 19 a5 15 0a 0a 0a a8 4c c0 80");
        Put(0xc0, "a5 19 99 00 02 a5 18 99 03 02 a5 19 18 69 08 99 04 02 a5 18 99 07 02 60");
        var cartridge = Cartridge(Convert.ToHexString(bytes));
        var files = Trace(cartridge, 2, [0x8041, 0x8046]);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.ChooseAction_00017_8017;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var copies = new DrawingCopies(console);
                    copies.Drawn += copy =>
                    {
                        var entry = copy.Entry;
                        record($"{entry.Slot} {entry.Position.X},{entry.Position.Y} sprite {copy.Sprite} {copy.ScreenX},{copy.ScreenY}");
                    };
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var events = new List<string>();
        observe(console, events.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            ram[0x411] = 3;
            ram[0x402] = 5;
            ram[0x412] = 10;
        };

        // Act
        console.RunFrame(program);

        // Assert
        Assert.That(events.Take(4), Is.EqualTo(new[]
        {
            "1 1,3 sprite 2 16,48", "1 1,3 sprite 3 16,56",
            "2 4,10 sprite 4 64,160", "2 4,10 sprite 5 64,168"
        }));
        Assert.That(events.Any(item => item.Contains("sprite 60") || item.Contains("sprite 61")), Is.False);
        Assert.That(console.Peek(0x2F0), Is.GreaterThan(0));
        Assert.That(files["Rules/README.txt"], Does.Contain("DrawingCopies.Drawn"));
        var noDrawing = Trace(ScheduledActions(), 1, [0x8041, 0x8046]);
        Assert.That(noDrawing.Keys.Any(key => key.EndsWith("DrawingCopies.cs")), Is.False);
    }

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
