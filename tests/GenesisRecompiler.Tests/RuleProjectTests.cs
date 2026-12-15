using System.Diagnostics;
using System.Text.Json;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RuleProjectTests
{
    [Test]
    public void genesis_map_should_connect_profile_portable_rules_timed_calls_and_mod_targets()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x1F0, 0x4520)
            .Words(0x200, 0x1438, 0x9000, 0x5302, 0x11C2, 0x9000, 0x4E75);
        var folder = Directory.CreateTempSubdirectory();
        var output = folder.FullName;
        var writer = new ProjectWriter();

        // Act
        var project = writer.Write(rom.Bytes, output, "Counter", new Dictionary<string, string>());

        // Assert
        try
        {
            Assert.That(project.Files, Does.Contain("map.txt").And.Contain("Recompiled/Rules/README.txt"));
            var map = File.ReadAllText(Path.Combine(output, "map.txt"));
            var guide = File.ReadAllText(Path.Combine(output, "Recompiled/Rules/README.txt"));
            Assert.That(map, Does.Contain("Genesis PAL").And.Contain("53203424").And.Contain("313 lines/frame")
                .And.Contain("Recompiled/Rules/README.txt").And.Contain("rule-visits.tsv")
                .And.Contain("Contracts/README.txt").And.Contain("Counter.csproj"));
            Assert.That(guide, Does.Contain("Genesis PAL").And.Contain("Recompiled/Rules/Update_000204.cs")
                .And.Contain("OriginalAmount").And.Contain("Amounts.Update_000204.Calculated")
                .And.Contain("amount.ram-FF9000.u8.subtract-1/1").And.Contain("Routine000200"));
            var link = guide.Split('\n').Single(line => line.Contains("Routine000200"));
            var file = link.Split(' ', StringSplitOptions.RemoveEmptyEntries).Single(item => item.EndsWith(".cs"));
            var timed = File.ReadAllText(Path.Combine(output, file));
            Assert.That(timed, Does.Contain("Routine000200()").And.Contain("Amounts.Update_000204.Update("));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void standalone_project_should_compile_each_recovered_rule_once()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x1438, 0x9000, 0x5302, 0x11C2, 0x9000, 0x4E75);
        var folder = Directory.CreateTempSubdirectory();
        var project = new ProjectWriter().Write(rom.Bytes, folder.FullName, "RuleGame", new Dictionary<string, string>());
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder.FullName,
            ArgumentList = { "msbuild", project.ProjectFile, "-getItem:Compile" },
            RedirectStandardOutput = true
        };

        // Act
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        using var items = JsonDocument.Parse(output);
        var paths = items.RootElement.GetProperty("Items").GetProperty("Compile").EnumerateArray()
            .Select(item => item.GetProperty("FullPath").GetString()).ToArray();
        var rule = Directory.GetFiles(Path.Combine(folder.FullName, "Recompiled", "Rules"), "*.cs").Single();
        folder.Delete(true);

        // Assert
        Assert.That(process.ExitCode, Is.Zero);
        Assert.That(paths.Count(path => path == rule), Is.EqualTo(1));
    }
}
