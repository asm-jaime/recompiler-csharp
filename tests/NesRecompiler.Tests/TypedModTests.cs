using System.Text.Json;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void nes_host_should_bind_an_approved_amount_modifier_to_the_timed_game()
    {
        // Arrange
        var cartridge = Cartridge("a5 20 18 69 02 85 20 4c 07 80");
        var files = Trace(cartridge, 1);
        var program = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "amount.ram-20.u8.add-2/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "double", operation = "Multiply", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), "public override long Multiply(uint original) => 2;");

        // Act
        new GameMods().Install(root.FullName, console, program);
        console.RunFrame(program);
        var clean = DendyConsole.PowerOn(cartridge);
        clean.RunFrame(CompileGameSources(files));

        // Assert
        Assert.That(clean.Peek(0x20), Is.EqualTo(2));
        Assert.That(console.Peek(0x20), Is.EqualTo(4));
        Assert.That(files["Rules/Amounts/AmountRules.cs"], Does.Contain(profile.target));
        root.Delete(true);
    }

    [Test]
    public void typed_horizontal_restriction_should_follow_live_facing_and_survive_private_renaming()
    {
        // Arrange
        var cartridge = DirectionTable();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new NesRecompiler.Discovery.ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 6, new() { [4] = 128 });
        var automatic = new ProjectSource().Write(compilation, cartridge, map);
        var named = new ProjectSource().Write(compilation, cartridge, map, new Dictionary<string, string>
        {
            ["Actor_0300_0310"] = "Mover",
            ["Actor_0300_0310.X"] = "Column",
            ["CommitX_00068_8068"] = "AllowColumn"
        });
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "horizontal.ram-300-310/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "limit", operation = "Restrict", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), """
            public override bool CanCommitHorizontal(Actor actor, Position target)
            {
                if (actor.Slot == 0 && actor.Facing == Direction.Right && actor.Position.X <= 1 && target.X > 1)
                {
                    return false;
                }
                return base.CanCommitHorizontal(actor, target);
            }
            """);
        DendyConsole Play(Dictionary<string, string> files, bool install)
        {
            var program = CompileGameSources(files);
            var console = DendyConsole.PowerOn(cartridge);
            if (install)
            {
                new GameMods().Install(root.FullName, console, program);
            }
            for (var frame = 1; frame <= 7; frame++)
            {
                if (frame == 4)
                {
                    console.PlayerOne = 128;
                }
                console.RunFrame(program);
            }
            return console;
        }

        // Act
        var original = Play(automatic, false);
        var restricted = Play(automatic, true);
        var regenerated = Play(named, true);

        // Assert
        Assert.That(original.Peek(0x300), Is.GreaterThan(1));
        Assert.That(restricted.Peek(0x300), Is.EqualTo(1));
        Assert.That(restricted.Peek(0x207), Is.EqualTo(1));
        Assert.That(restricted.Peek(0x310), Is.EqualTo(original.Peek(0x310)));
        Assert.That(restricted.Peek(0x311), Is.EqualTo(original.Peek(0x311)));
        Assert.That(regenerated.Peek(0x300), Is.EqualTo(1));
        Assert.That(regenerated.Peek(0x207), Is.EqualTo(1));
        root.Delete(true);
    }
}
