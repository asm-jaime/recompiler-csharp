using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void typed_gameplay_should_follow_a_live_actor_through_turn_veto_commit_and_draw()
    {
        // Arrange
        var cartridge = TurningActors();
        var files = Trace(cartridge, 4);
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var actors = new LiveActors(console);
                    actors.Selected += actor =>
                        record($"select {actor.Slot} {actor.Request} {actor.Facing} {actor.Position.X},{actor.Position.Y}");
                    actors.Proposed += step =>
                        record($"try {step.Actor.Slot} {step.Actor.Facing} {step.Actor.Position.X},{step.Actor.Position.Y} -> {step.Target.X},{step.Target.Y}");
                    actors.Finished += result =>
                        record($"{result.Outcome} {result.Actor.Slot} {result.Actor.Position.X},{result.Actor.Position.Y}");
                    actors.Drawn += copy =>
                        record($"draw {copy.Slot} sprite {copy.Sprite} {copy.Screen.X},{copy.Screen.Y}");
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
                ram[0x40] = 1;
            }
            if (frame == 3)
            {
                ram[0x40] = 0;
                ram[0x350] = 4;
                ram[0x352] = 0;
            }
            if (frame == 4)
            {
                ram[0x332] = 0;
                ram[0x331] = 1;
                ram[0x301] = 72;
                ram[0x311] = 8;
                ram[0x321] = 2;
                ram[0x341] = 3;
                ram[0x340] = 0;
            }
        };

        // Act
        for (var frame = 1; frame <= 4; frame++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(events, Is.EqualTo(new[]
        {
            "select 2 Down Down 40,56", "try 2 Down 40,56 -> 40,57", "Committed 2 40,57", "draw 2 sprite 1 40,57",
            "select 0 Right Down 19,22", "try 0 Right 19,24 -> 20,24", "Blocked 0 19,24", "draw 0 sprite 0 19,24",
            "select 2 Down Down 40,57", "try 2 Down 40,57 -> 40,58", "Committed 2 40,58", "draw 2 sprite 0 40,58",
            "select 0 Right Right 19,24", "try 0 Right 19,24 -> 20,24", "Committed 0 20,24", "draw 0 sprite 1 20,24",
            "select 1 Left Right 72,8", "try 1 Left 72,8 -> 71,8", "Committed 1 71,8", "draw 1 sprite 0 71,8",
            "select 0 None Right 20,24", "Idle 0 20,24", "draw 0 sprite 1 20,24"
        }));
        Assert.That(console.Peek(0x301), Is.EqualTo(71));
        Assert.That(console.Peek(0x207), Is.EqualTo(20));
    }

    private NromCartridge TurningActors()
    {
        return Cartridge("""
            a9 01 8d 30 03 8d 32 03 8d 20 03 8d 22 03 8d 42 03
            a9 02 8d 40 03 a9 13 8d 00 03 a9 16 8d 10 03
            a9 28 8d 02 03 a9 38 8d 12 03 a9 04 8d 52 03
            a9 80 8d 00 20 4c 34 80
            a2 02 bd 30 03 f0 14 86 15 20 5b 80
            bc 50 03 bd 00 03 99 03 02 bd 10 03 99 00 02
            ca 10 e4 a9 02 8d 14 40 40
            bd 40 03 f0 3b dd 20 03 f0 0e
            9d 20 03 bd 10 03 18 69 04 29 f8 9d 10 03
            bd 20 03 29 03 a8 b9 9c 80 18 7d 00 03 85 30 b9 a0 80 18 7d 10 03 85 31
            b5 40 d0 0c a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            00 00 01 ff 00 01 00 00
            """, 0x37);
    }

    private IRecompiledProgram CompileGameSources(Dictionary<string, string> files) =>
        CompileGameSources(files, null, out _);

    private IRecompiledProgram CompileGameSources(Dictionary<string, string> files, string? caller,
        out Action<DendyConsole, Action<string>> watch)
    {
        var context = new AssemblyLoadContext(Guid.NewGuid().ToString(), isCollectible: true);
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(DendyConsole).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToList();
        Assembly Compile(string name, IEnumerable<string> sources)
        {
            var compilation = CSharpCompilation.Create(name, sources.Select(source => CSharpSyntaxTree.ParseText(source)),
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            var result = compilation.Emit(stream);
            Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
            references.Add(MetadataReference.CreateFromImage(stream.ToArray()));
            stream.Position = 0;
            return context.LoadFromStream(stream);
        }
        var game = Compile("Game", files.Where(file => file.Key.EndsWith(".cs") &&
            !file.Key.StartsWith("Gameplay/") && !file.Key.StartsWith("Facts/")).Select(file => file.Value));
        watch = null!;
        if (caller != null)
        {
            var observer = Compile("Observer", [caller]).GetType("Caller", true)!;
            watch = observer.GetMethod("Watch")!.CreateDelegate<Action<DendyConsole, Action<string>>>(Activator.CreateInstance(observer));
        }
        var program = (IRecompiledProgram)Activator.CreateInstance(game.GetType("RecompiledProgram", true)!)!;
        context.Unload();
        return program;
    }
}
