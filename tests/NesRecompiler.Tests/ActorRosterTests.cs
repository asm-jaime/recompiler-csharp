using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void actor_roster_should_use_the_live_dispatch_table_and_include_reused_slots()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 05 8d 20 03 a9 06 8d 22 03 a9 80 8d 00 20 4c 0f 80
            a9 00 85 17 a9 02 85 15
            a6 15 20 29 80 c6 15 10 f7 a9 02 8d 14 40 40
            bd 20 03 4a 29 06 a8 b9 7f 80 85 11 b9 80 80 85 12 6c 11 00
            60
            bd 20 03 29 03 a8 b9 77 80 18 7d 00 03 85 30 b9 7b 80 18 7d 10 03 85 31
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            a4 17 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 84 17 60
            00 01 00 ff ff 00 01 00 3d 80 3e 80 3d 80 3d 80
            """, 0x12);
        var files = Trace(cartridge, 4, [0x803D, 0x803E]);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var roster = new ActorRoster(console);
                    record($"slots {roster.Count} last {roster.Read(2).Action}");
                    foreach (var actor in roster.Updating())
                    {
                        record($"{actor.Slot} {actor.Action} {actor.Facing} {actor.Position.X},{actor.Position.Y}");
                    }
                }
            }
            """, out var read);
        var console = DendyConsole.PowerOn(cartridge);
        var snapshots = new List<string>();
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 3)
            {
                ram[0x321] = 7;
                ram[0x322] = 0;
                ram[0x301] = 70;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        read(console, snapshots.Add);
        console.RunFrame(program);
        read(console, snapshots.Add);

        // Assert
        Assert.That(snapshots, Is.EqualTo(new[]
        {
            "slots 3 last Movement", "2 Movement Down 0,1", "0 Movement Right 1,0",
            "slots 3 last NoUpdate", "1 Movement Left 69,0", "0 Movement Right 2,0"
        }));
    }
}
