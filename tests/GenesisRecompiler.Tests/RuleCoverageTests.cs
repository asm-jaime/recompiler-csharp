using System.Security.Cryptography;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RuleCoverageTests
{
    [Test]
    public void script_should_separate_executed_rules_device_accesses_and_timed_fallback_by_genesis_instruction()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var rom = new VideoPortProgram()
            .Words(0x3638, 0x9000, 0x5043, 0x31C3, 0x9000)
            .Register(15, 2).Words(0x3039, 0x00C0, 0x0004, 0x60FE).Build();
        rom[0x1F0] = (byte)'E';
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var host = new GameHost("Test", Convert.ToHexStringLower(SHA1.HashData(rom)),
            machine => (IRecompiledProgram)Activator.CreateInstance(program, machine)!);
        var script = Path.Combine(folder.FullName, "script.txt");
        var game = Path.Combine(folder.FullName, "game.bin");
        var report = Path.Combine(folder.FullName, "recovery.tsv");
        File.WriteAllBytes(game, rom);
        File.WriteAllText(script, "wait 2");

        // Act
        var status = host.Main(["--original", "--script", script, folder.FullName, game]);

        // Assert
        Assert.That(status, Is.Zero);
        Assert.That(File.Exists(report), Is.True, report);
        var rows = File.ReadAllLines(report);
        Assert.That(rows.Take(6), Is.EqualTo(new[]
        {
            "Console\tRegion\tMasterClockHz\tMasterCyclesPerInstruction\tCPU\tVisits\tBinding\tDetail",
            "Genesis\tPAL\t53203424\t56\t000200\t1\tFallback\tNo recovered rule",
            "Genesis\tPAL\t53203424\t56\t000204\t1\tRule\tRecompiled/Rules/Update_000204.cs",
            "Genesis\tPAL\t53203424\t56\t000206\t1\tFallback\tNo recovered rule",
            "Genesis\tPAL\t53203424\t56\t00020A\t1\tHardware\tDevice access",
            "Genesis\tPAL\t53203424\t56\t000212\t1\tHardware\tDevice access"
        }));
        Assert.That(rows.Length, Is.EqualTo(7));
        Assert.That(rows.Last(), Does.Match(@"^Genesis\tPAL\t53203424\t56\t000218\t[1-9]\d{4}\tFallback\tNo recovered rule$"));
        folder.Delete(true);
    }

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
