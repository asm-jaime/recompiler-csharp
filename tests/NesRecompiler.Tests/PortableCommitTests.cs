using System.Text.Json;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void portable_turn_and_timed_write_should_share_the_horizontal_commit_after_both_vetoes()
    {
        // Arrange
        var cartridge = TwoAxisTurn();
        var files = Trace(cartridge, 4);
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "horizontal.ram-300-310/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "limit", operation = "Restrict", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), """
            public override bool CanCommitHorizontal(Actor actor, Position target) => actor.Slot != 0;
            """);
        (byte Column, byte Row, string Report) Run()
        {
            var program = CompileGameSources(files, """
                using Recovered.Actor_0300_0310;
                using NesRecompiler.Runtime;

                public sealed class Caller
                {
                    public void Watch(DendyConsole console, System.Action<string> record)
                    {
                        var movement = new Movement();
                        var calls = 0;
                        movement.CanCommitHorizontal = (actor, target) =>
                        {
                            calls++;
                            return actor.Slot != 0;
                        };
                        var actor = new Actor(0, Direction.Right, Direction.Up, new Position(19, 22));
                        var first = movement.Update(actor, 1, () => throw new System.Exception());
                        var second = movement.Update(actor, 0, () => 1);
                        var stored = movement.Update(actor, 0, () => 0);
                        var other = movement.Update(actor with { Slot = 1 }, 0, () => 0);
                        record($"{first.Outcome} {second.Outcome} {calls} {stored.Actor.Position.X} {other.Actor.Position.X}");
                    }
                }
                """, out var watch);
            var console = DendyConsole.PowerOn(cartridge);
            var report = "";
            watch(console, value => report = value);
            new GameMods().Install(root.FullName, console, program);
            console.RunFrame(program);
            console.RunFrame(program);
            return (console.Peek(0x300), console.Peek(0x310), report);
        }

        // Act
        var normal = Run();
        const string source = "Rules/Actor_0300_0310/Movement.cs";
        files[source] = files[source].Replace("return currentX;", "return (byte)(currentX + 2);");
        var changed = Run();

        // Assert
        Assert.That(normal, Is.EqualTo((16, 24, "Blocked Blocked 2 16 17")));
        Assert.That(changed, Is.EqualTo((18, 24, "Blocked Blocked 2 18 17")));
        root.Delete(true);
    }
}
