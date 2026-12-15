using System.Security.Cryptography;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RuleCoverageTests
{
    [Test]
    public void script_should_report_only_executed_register_rules_and_the_selected_genesis_clock()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var rom = new VideoPortProgram()
            .Words(0x3638, 0x9000, 0x5043, 0x31C3, 0x9000, 0x60FE).Build();
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var host = new GameHost("Test", Convert.ToHexStringLower(SHA1.HashData(rom)),
            machine => (IRecompiledProgram)Activator.CreateInstance(program, machine)!);
        var script = Path.Combine(folder.FullName, "script.txt");
        var game = Path.Combine(folder.FullName, "game.bin");
        var report = Path.Combine(folder.FullName, "rule-visits.tsv");
        File.WriteAllBytes(game, rom);
        File.WriteAllText(script, "wait 2");

        // Act
        var status = host.Main(["--original", "--script", script, folder.FullName, game]);

        // Assert
        Assert.That(status, Is.Zero);
        Assert.That(File.Exists(report), Is.True);
        Assert.That(File.ReadAllLines(report), Is.EqualTo(new[]
        {
            "Console\tRegion\tMasterClockHz\tMasterCyclesPerInstruction\tSource\tVisits",
            "Genesis\tNTSC\t53693175\t56\tRecompiled/Rules/Update_000204.cs\t1"
        }));
        folder.Delete(true);
    }
}
