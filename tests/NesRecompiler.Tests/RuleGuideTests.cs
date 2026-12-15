namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void game_map_should_lead_from_named_actor_to_live_decision_timed_edit_and_mod_target()
    {
        // Arrange
        Dictionary<string, string> Generate(Runtime.NromCartridge cartridge, Dictionary<string, string>? names = null)
        {
            var compilation = new NesPipeline().CompileGame(cartridge);
            var map = new Discovery.ExecutionMap(cartridge, compilation.Instructions);
            map.Run(new SourceCompiler().Compile(compilation.Source), 4, []);
            return new ProjectSource().Write(compilation, cartridge, map, names, includeModTemplate: true);
        }
        var cartridge = TwoAxisTurn();
        var aliases = new Dictionary<string, string> { ["Actor_0300_0310"] = "Courier" };

        // Act
        var files = Generate(cartridge, aliases);
        var automatic = Generate(cartridge);
        var scalar = Generate(CellActor());
        var indexed = Generate(TwoActors());
        var report = Trace(CellActor(), 4);

        // Assert
        var overview = files["map.txt"];
        Assert.That(overview, Does.StartWith("NES / Dendy").And.Contain("Recovered.Courier (user name)")
            .And.Contain("Rules/Courier/Movement.cs").And.Contain("LiveActors.Attempted")
            .And.Contain("StepChecks.Check").And.Contain("Movement.ProposeX")
            .And.Contain("CanCommitHorizontal").And.Contain("horizontal.ram-300-310/1")
            .And.Contain("Contracts/README.txt").And.Contain("Rules/README.txt"));
        Assert.That(overview.IndexOf("Recovered.Courier"), Is.LessThan(overview.IndexOf("fields.tsv")));
        Assert.That(files["Rules/README.txt"].Split("Recovered.")[1], Does.StartWith("Courier"));
        Assert.That(automatic["map.txt"], Does.Contain("Recovered.Actor_0300_0310 (generated name)"));
        Assert.That(scalar["map.txt"], Does.Contain("LiveActor.Requested").And.Contain("Movement.CanMove")
            .And.Not.Contain("CanCommitHorizontal").And.Contain("Contracts/README.txt"));
        Assert.That(report["map.txt"], Does.StartWith("Dendy | trace").And.Not.Contain("Contracts/README.txt"));
        Assert.That(indexed["map.txt"], Does.Contain("IndexedStep.Run").And.Contain("IndexedStep.Choose"));
    }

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
