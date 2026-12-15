using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void typed_cell_restriction_should_veto_only_checked_steps_for_the_selected_direction_and_position()
    {
        // Arrange
        var cartridge = CellActor();
        var files = Trace(cartridge, 4);
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "cell.ram-40-41-42-43.size-8/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "edge", operation = "Restrict", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), """
            public override bool CanEnterCell(Position current, Direction request)
            {
                if (current.X >= 31 && current.Y == 6 && request == Direction.Right)
                {
                    return false;
                }
                return base.CanEnterCell(current, request);
            }
            """);
        (byte X, byte Y) Run(bool install, byte input, byte column, byte offset, byte blocked = 0)
        {
            var program = CompileGameSources(files);
            var console = DendyConsole.PowerOn(cartridge);
            if (install)
            {
                new GameMods().Install(root.FullName, console, program);
            }
            console.FrameStarting += (frame, ram, pads) =>
            {
                if (frame == 2)
                {
                    ram[0x10] = input;
                    ram[0x11] = blocked;
                    ram[0x40] = column;
                    ram[0x41] = offset;
                    ram[0x43] = 6;
                }
            };
            console.RunFrame(program);
            console.RunFrame(program);
            return (console.Peek(0x207), console.Peek(0x204));
        }

        // Act
        var normal = Run(false, 2, 3, 7);
        var denied = Run(true, 2, 3, 7);
        var earlier = Run(true, 2, 2, 7);
        var inward = Run(true, 2, 4, 1);
        var leaving = Run(true, 1, 4, 0);
        var obstacle = Run(true, 2, 2, 7, 1);

        // Assert
        Assert.That(normal, Is.EqualTo((32, 5)));
        Assert.That(denied, Is.EqualTo((31, 6)));
        Assert.That(earlier, Is.EqualTo((24, 5)));
        Assert.That(inward, Is.EqualTo((34, 6)));
        Assert.That(leaving, Is.EqualTo((31, 5)));
        Assert.That(obstacle, Is.EqualTo((23, 6)));
        Assert.That(files["Rules/README.txt"], Does.Contain(profile.target).And.Contain("CanEnterCell"));
        root.Delete(true);
    }

    [Test]
    public void fact_replay_should_reject_a_different_image_before_reading_mod_manifests()
    {
        // Arrange
        var expected = Cartridge("a5 20 18 69 02 85 20 4c 07 80");
        var different = Cartridge("a5 20 18 69 03 85 20 4c 07 80");
        var program = CompileGameSources(Trace(expected, 1));
        var root = Directory.CreateTempSubdirectory();
        File.WriteAllText(Path.Combine(root.CreateSubdirectory("mods").FullName, "mod.json"), "{");

        // Act
        var error = Assert.Throws<InvalidDataException>(() => new FactRun(different, program, root.FullName));

        // Assert
        Assert.That(error!.Message, Does.Contain(expected.ImageSha256).And.Contain(different.ImageSha256));
        root.Delete(true);
    }

    [Test]
    public void fact_replay_should_apply_legacy_hooks_and_typed_amounts_in_the_same_order_as_play()
    {
        // Arrange
        var cartridge = Cartridge("a5 20 18 69 02 85 20 4c 07 80");
        var files = Trace(cartridge, 1);
        var root = Directory.CreateTempSubdirectory();
        var image = cartridge.ImageSha256.ToLowerInvariant();
        var profiles = new Dictionary<string, object> { [image] = new { target = "amount.ram-20.u8.add-2/1" } };
        var manifest = new { contract = "retro.gameplay/1", id = "double", operation = "Multiply", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), "public override long Multiply(uint original) => 2;");
        var legacy = """
            using System;
            public sealed class GameplayV1(string settings)
            {
                public void BeforeInstruction(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
                {
                    registers[0] = byte.Parse(settings);
                }
            }
            """;
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create("Legacy", [CSharpSyntaxTree.ParseText(legacy)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        Assert.That(compilation.Emit(stream).Success, Is.True);
        var path = Path.Combine(root.FullName, "mods", "ZLegacy");
        File.WriteAllBytes(path + ".dll", stream.ToArray());
        File.AppendAllText(Path.Combine(root.FullName, "trusted-mods.txt"),
            Environment.NewLine + Convert.ToHexString(SHA256.HashData(stream.ToArray())));
        profiles[image] = new { before = new[] { "00003" }, settings = "41" };
        File.WriteAllText(path + ".json", JsonSerializer.Serialize(new { contract = "nes.gameplay/1", profiles }));
        var program = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var replay = new FactRun(cartridge, CompileGameSources(files), root.FullName);
        var clean = new FactRun(cartridge, CompileGameSources(files), null);

        // Act
        new GameMods().Install(root.FullName, console, program);
        console.RunFrame(program);
        replay.Play(1, []);
        clean.Play(1, []);

        // Assert
        Assert.That(clean.Read(1, 0x20), Is.EqualTo(2));
        Assert.That(console.Peek(0x20), Is.EqualTo(45));
        Assert.That(replay.Read(1, 0x20), Is.EqualTo(console.Peek(0x20)));
        root.Delete(true);
    }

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
