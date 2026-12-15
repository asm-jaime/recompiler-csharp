using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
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
