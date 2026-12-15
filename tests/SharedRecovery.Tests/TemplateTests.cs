using System.Diagnostics;
using System.Security.Cryptography;
using Retro.Modding;

namespace SharedRecovery.Tests;

public sealed class TemplateTests
{
    [Test]
    public void both_generators_should_ship_an_independent_buildable_modifier_template_with_contract_and_profile()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var nes = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(nes);
        nes[4] = nes[5] = 1;
        Convert.FromHexString("A52018690285204C0780").CopyTo(nes, 16);
        Convert.FromHexString("008000800080").CopyTo(nes, 16 + 0x3FFA);
        var genesis = new byte[1024];
        Convert.FromHexString("00FFFE0000000200").CopyTo(genesis, 0);
        "SEGA MEGA DRIVE"u8.CopyTo(genesis.AsSpan(0x100));
        Convert.FromHexString("14389000530211C2900060FE").CopyTo(genesis, 0x200);
        var command = Path.Combine(AppContext.BaseDirectory, "nes-recompile.dll");

        // Act
        var first = GenerateAndInstall(root, nes, "first", command, "--trace", "1");
        var second = GenerateAndInstall(root, genesis, "second", command, "Sample");

        // Assert
        Check(first, Convert.ToHexStringLower(SHA256.HashData(nes)), "amount.ram-20.u8.add-2/1");
        Check(second, Convert.ToHexStringLower(SHA1.HashData(genesis)), "amount.ram-FF9000.u8.subtract-1/1");
        root.Delete(true);
    }

    private string GenerateAndInstall(DirectoryInfo root, byte[] image, string name, params string[] command)
    {
        var folder = root.CreateSubdirectory(name).FullName;
        File.WriteAllBytes(Path.Combine(folder, "image"), image);
        Run(folder, [command[0], "image", "generated", .. command.Skip(1)]);
        Directory.Move(Path.Combine(folder, "generated", "Contracts"), Path.Combine(folder, "kit"));
        Directory.Delete(Path.Combine(folder, "generated"), true);
        File.Delete(Path.Combine(folder, "image"));
        Run(folder, "build", "kit/Extra/Extra.csproj", "-c", "Release", "-o", "mods", "-warnaserror");
        var hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "mods", "Extra.dll")));
        File.WriteAllText(Path.Combine(folder, "trusted-mods.txt"), Convert.ToHexString(hash));
        return folder;
    }

    private void Check(string folder, string image, string target)
    {
        var guide = File.ReadAllText(Path.Combine(folder, "kit", "README.txt"));
        Assert.That(guide, Does.Contain("Extra.csproj").And.Contain("trusted-mods.txt").And.Contain("--no-mods"));
        Assert.That(Directory.GetFiles(Path.Combine(folder, "mods"), "*.dll").Select(Path.GetFileName),
            Is.EquivalentTo(new[] { "Extra.dll" }));
        var plan = new ModLoader().Load(folder, image, new Dictionary<string, Capability> { [target] = Capability.Amount });
        Assert.That(plan.Amount(target, 2, 255), Is.EqualTo(3));
    }

    private void Run(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.Zero, output.Result + error);
    }
}
