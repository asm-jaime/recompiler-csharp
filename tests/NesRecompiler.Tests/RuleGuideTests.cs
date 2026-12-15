namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void rule_guide_should_link_live_calls_portable_code_and_the_timed_edit_point()
    {
        // Arrange
        var cartridge = CellActor();
        var compilation = new NesPipeline().CompileGame(cartridge);
        var map = new Discovery.ExecutionMap(cartridge, compilation.Instructions);
        map.Run(new SourceCompiler().Compile(compilation.Source), 4, []);
        var names = new Dictionary<string, string> { ["CellActor_0040_0042"] = "Walker" };

        // Act
        var files = new ProjectSource().Write(compilation, cartridge, map, names);
        var indexed = Trace(TwoActors(), 4);
        var guarded = Trace(TurningActors(), 4);

        // Assert
        Assert.That(files.ContainsKey("Rules/README.txt"), Is.True);
        var guide = files["Rules/README.txt"];
        Assert.That(guide, Does.Contain("Dendy").And.Contain("Recovered.Walker")
            .And.Contain("Rules/Walker/Movement.cs").And.Contain("Movement.Update")
            .And.Contain("Recompiled/Walker/LiveActor.cs").And.Contain("LiveActor.Drawn")
            .And.Contain("Movement.CanMove").And.Contain("decisions.tsv"));
        var links = files["decisions.tsv"].Split('\n').Where(line => line.Contains("Veto\t"))
            .Select(line => line.Split('\t')[6]).ToArray();
        Assert.That(links, Has.Length.EqualTo(4));
        foreach (var link in links)
        {
            Assert.That(guide, Does.Contain(link));
            var parts = link.Split(':');
            Assert.That(files[parts[0]].Split('\n')[int.Parse(parts[1]) - 1], Does.Contain(".CanMove("));
        }
        Assert.That(indexed["Rules/README.txt"], Does.Contain("IndexedStep.Choose").And.Contain("IndexedStep.Advance"));
        Assert.That(guarded["Rules/README.txt"], Does.Contain("LiveActors.Selected").And.Contain("Movement.CanMove"));
        Assert.That(Trace(Cartridge("4c 00 80"), 1).ContainsKey("Rules/README.txt"), Is.False);
        CompileGameSources(files);
    }
}
