using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void drawing_events_should_capture_stored_bytes_before_a_following_hook_reuses_the_buffer()
    {
        // Arrange
        var helper = Cartridge("""
            a9 18 8d 00 03 a9 28 8d 10 03 a9 38 8d 01 03 a9 48 8d 11 03
            a9 80 8d 00 20 4c 19 80
            a2 01 86 15 bd 00 03 85 30 bd 10 03 85 31
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            bc 10 03 bd 00 03 aa 20 52 80 a6 15 ca 10 d9
            a2 7f a0 01 20 52 80 a9 02 8d 14 40 40
            86 30 84 31 a6 32 a5 31 38 e9 04 9d 00 02 a5 30 38 e9 02 9d 03 02
            8a 18 69 04 85 32 60
            """, 0x1C);
        string FirstCopy(NromCartridge cartridge, string name, string observer, string screenX, int next, int address)
        {
            var files = Trace(cartridge, 4);
            var game = CompileGameSources(files, $$"""
                using NesRecompiler.Runtime;
                using Recovered.{{name}};

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var actor = new {{observer}}(console);
                        actor.Drawn += copy => record(copy.{{screenX}}.ToString());
                    }
                }
                """, out var observe);
            var console = DendyConsole.PowerOn(cartridge);
            var copies = new List<string>();
            console.BeforeInstruction(next, (frame, pc, offset, ram, registers) => ram[address] = 222);
            observe(console, copies.Add);
            console.RunFrame(game);
            console.RunFrame(game);
            Assert.That(console.Peek((ushort)address), Is.EqualTo(222));
            return copies.First();
        }

        // Act
        var shared = FirstCopy(helper, "Actor_0300_0310", "DrawingCopies", "ScreenX", 0x68, 0x203);
        var indexed = FirstCopy(TurningActors(), "Actor_0300_0310", "LiveActors", "Screen.X", 0x52, 0x207);
        var scalar = FirstCopy(CellActor(), "CellActor_0040_0042", "LiveActor", "ScreenX", 0x102, 0x207);

        // Assert
        Assert.That((shared, indexed, scalar), Is.EqualTo(("54", "40", "4")));
    }

    [Test]
    public void drawing_helper_should_report_live_copies_and_forget_the_slot_after_return()
    {
        // Arrange
        var cartridge = Cartridge("""
            a9 18 8d 00 03 a9 28 8d 10 03 a9 38 8d 01 03 a9 48 8d 11 03
            a9 80 8d 00 20 4c 19 80
            a2 01 86 15 bd 00 03 85 30 bd 10 03 85 31
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03
            bc 10 03 bd 00 03 aa 20 52 80 a6 15 ca 10 d9
            a2 7f a0 01 20 52 80 a9 02 8d 14 40 40
            86 30 84 31 a6 32 a5 31 38 e9 04 9d 00 02 a5 30 38 e9 02 9d 03 02
            8a 18 69 04 85 32 60
            """, 0x1C);
        var files = Trace(cartridge, 3);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var copies = new DrawingCopies(console);
                    copies.Drawn += copy => record($"{copy.Slot} {copy.X},{copy.Y} to {copy.Sprite} {copy.ScreenX},{copy.ScreenY}");
                }
            }
            """, out var observe);
        var console = DendyConsole.PowerOn(cartridge);
        var drawings = new List<string>();
        observe(console, drawings.Add);
        console.FrameStarting += (frame, ram, pads) =>
        {
            if (frame == 3)
            {
                ram[0x32] = 0xF4;
                ram[0x301] = 1;
            }
        };

        // Act
        console.RunFrame(program);
        console.RunFrame(program);
        console.RunFrame(program);

        // Assert
        Assert.That(drawings, Is.EqualTo(new[]
        {
            "1 56,72 to 0 54,68", "0 24,40 to 1 22,36", "1 1,72 to 61 255,68", "0 24,40 to 62 22,36"
        }));
        Assert.That(console.Peek(0x2FF), Is.EqualTo(125));
    }
}
