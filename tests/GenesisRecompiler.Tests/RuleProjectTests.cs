using System.Diagnostics;
using System.Text.Json;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class RuleProjectTests
{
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
