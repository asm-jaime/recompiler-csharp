using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Recompiler.Core;

namespace NesRecompiler.Tests;

public sealed class SharedMovementTests
{
    [Test]
    public void shared_movement_should_wrap_signed_steps_at_the_coordinate_width()
    {
        // Arrange
        var cases = new Dictionary<int, Displacement> { [2] = new(3, 0), [5] = new(0, -2) };

        // Act
        var narrow = Move(new MovementModel("Narrow", 8, cases, new TurnAlignment(Axis.X, 4, 0xF8)));
        var wide = Move(new MovementModel("Wide", 16, cases, new TurnAlignment(Axis.Y, 8, 0xFFF0)));
        var full = Move(new MovementModel("Full", 32, cases, new TurnAlignment(Axis.X, 0, -1)));

        // Assert
        Assert.That(narrow, Is.EqualTo(new uint[] { 1, 255, 0, 9 }));
        Assert.That(wide, Is.EqualTo(new uint[] { 257, 65535, 254, 16 }));
        Assert.That(full, Is.EqualTo(new uint[] { 257, uint.MaxValue, 254, 9 }));
    }

    private uint[] Move(MovementModel model)
    {
        var writer = new MovementSource(model);
        string[] sources = [writer.Values(), writer.Movement(), $$"""
            using Recovered.{{model.Name}};

            public sealed class Caller
            {
                public uint[] Run()
                {
                    var rule = new Movement();
                    var right = rule.Propose(new Position(254, 0), Direction.Right);
                    var up = rule.Propose(new Position(4, 1), Direction.Up);
                    var aligned = rule.Align(new Position(254, 9));
                    return [right.X, up.Y, aligned.X, aligned.Y];
                }
            }
            """];
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime") }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compilation = CSharpCompilation.Create(model.Name, sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join(Environment.NewLine, result.Diagnostics));
        var caller = Assembly.Load(stream.ToArray()).GetType("Caller", true)!;
        return caller.GetMethod("Run")!.CreateDelegate<Func<uint[]>>(Activator.CreateInstance(caller))();
    }
}
