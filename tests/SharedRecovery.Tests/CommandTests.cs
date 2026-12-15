using System.Diagnostics;

namespace SharedRecovery.Tests;

public sealed class CommandTests
{
    [Test]
    public void combined_cli_should_detect_images_honor_explicit_targets_and_explain_ambiguity()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var nes = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(nes);
        nes[4] = nes[5] = 1;
        Convert.FromHexString("4C0080").CopyTo(nes, 16);
        Convert.FromHexString("008000800080").CopyTo(nes, 16 + 0x3FFA);
        var genesis = new byte[1024];
        Convert.FromHexString("00FFFE0000000200").CopyTo(genesis, 0);
        "SEGA MEGA DRIVE"u8.CopyTo(genesis.AsSpan(0x100));
        genesis[0x1F0] = (byte)'E';
        Convert.FromHexString("60FE").CopyTo(genesis, 0x200);
        File.WriteAllBytes(Path.Combine(root.FullName, "first.bin"), nes);
        File.WriteAllBytes(Path.Combine(root.FullName, "second.nes"), genesis);
        "SEGA GENESIS"u8.CopyTo(nes.AsSpan(0x100));
        File.WriteAllBytes(Path.Combine(root.FullName, "both"), nes);
        (int Status, string Output, string Error) Run(params string[] arguments)
        {
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root.FullName,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                ArgumentList = { Path.Combine(AppContext.BaseDirectory, "nes-recompile.dll") }
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output.Result, error);
        }

        // Act
        var first = Run("first.bin", "old", "--trace", "1");
        var second = Run("second.nes", "genesis", "Sample");
        var ambiguous = Run("both", "unknown");
        var selected = Run("--target", "nes", "both", "explicit", "--static");
        var analysis = Run("--target", "genesis", "analyze", "second.nes");

        // Assert
        Assert.That(first.Status, Is.Zero, first.Error);
        Assert.That(second.Status, Is.Zero, second.Error);
        Assert.That(first.Output, Does.Contain("NES").And.Contain("Dendy").And.Contain("35464"));
        Assert.That(second.Output, Does.Contain("Genesis").And.Contain("PAL").And.Contain("53203424"));
        Assert.That(File.Exists(Path.Combine(root.FullName, "old", "Game.csproj")), Is.True);
        Assert.That(File.Exists(Path.Combine(root.FullName, "genesis", "Sample.csproj")), Is.True);
        Assert.That(ambiguous.Status, Is.Not.Zero);
        Assert.That(ambiguous.Error, Does.Contain("--target nes").And.Contain("--target genesis"));
        Assert.That(Directory.Exists(Path.Combine(root.FullName, "unknown")), Is.False);
        Assert.That(selected.Status, Is.Zero, selected.Error);
        Assert.That(analysis.Status, Is.Zero, analysis.Error);
        Assert.That(analysis.Output, Does.Contain("Genesis").And.Contain("PAL").And.Contain("53203424"));
        root.Delete(true);
    }
}
