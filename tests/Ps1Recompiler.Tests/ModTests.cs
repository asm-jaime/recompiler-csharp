using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ps1Recompiler.Host;
using Ps1Recompiler.Runtime;

namespace Ps1Recompiler.Tests;

public sealed class ModTests
{
    public sealed class SampleMod : IGameMod
    {
        public string Name => "sample";

        public void Install(Ps1Console console, string folder)
        {
            console.ModMemory[0] = byte.Parse(File.ReadAllText(Path.Combine(folder, "value.txt")));
        }
    }

    private Ps1Console CreateConsole()
    {
        return new Ps1Console(new byte[Ps1Console.BiosSize], null, "A");
    }

    private byte[] BuildMod(string name, int value)
    {
        var source = $$"""
            public sealed class ExternalMod : Ps1Recompiler.Host.IGameMod
            {
                public string Name => "{{name}}";

                public void Install(Ps1Recompiler.Runtime.Ps1Console console, string folder)
                {
                    console.ModMemory[1] = {{value}};
                    console.ModMemory[2] = (byte)System.IO.Path.GetFileName(folder).Length;
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        using var library = new MemoryStream();
        CSharpCompilation.Create(name + value, [CSharpSyntaxTree.ParseText(source)], references, options).Emit(library).Success.Should().BeTrue();
        return library.ToArray();
    }

    private string InstallLibrary(DirectoryInfo game, string name, byte[] library)
    {
        var root = Path.Combine(game.FullName, "mods");
        Directory.CreateDirectory(Path.Combine(root, name));
        File.WriteAllBytes(Path.Combine(root, name, "Patch.dll"), library);
        return root;
    }

    [Test]
    public void every_project_should_carry_a_release_script_for_separate_mods()
    {
        // Arrange
        var files = new Dictionary<string, string>();

        // Act
        new Recompiler.Core.ModTemplate().AddTo(files, "digest", ["amount.ram-10.u8.add-1/1"]);

        // Assert
        files["Contracts/command.release.sh"].Should().StartWith("#!/usr/bin/env bash").And.Contain("trusted-mods.txt");
        files["Contracts/Extra/Extra.json"].Should().Contain("amount.ram-10.u8.add-1/1");
    }

    [Test]
    public void approved_library_should_run_from_its_mod_folder()
    {
        // Arrange
        var game = Directory.CreateTempSubdirectory();
        var library = BuildMod("patch", 7);
        var root = InstallLibrary(game, "patch", library);
        File.WriteAllText(Path.Combine(game.FullName, "trusted-mods.txt"), Convert.ToHexStringLower(SHA256.HashData(library)) + "\r\n");
        var console = CreateConsole();

        // Act
        var installed = new ModLoader(typeof(ModTests).Assembly).Install(console, root);
        game.Delete(true);

        // Assert
        installed.Should().Equal("patch");
        console.ModMemory[1].Should().Be(7);
    }

    [Test]
    public void library_should_not_run_without_approval()
    {
        // Arrange
        var game = Directory.CreateTempSubdirectory();
        var root = InstallLibrary(game, "patch", BuildMod("patch", 8));
        File.WriteAllText(Path.Combine(game.FullName, "trusted-mods.txt"), new string('0', 64) + "\n");
        var console = CreateConsole();

        // Act
        var installed = new ModLoader(typeof(ModTests).Assembly).Install(console, root);
        game.Delete(true);

        // Assert
        installed.Should().BeEmpty();
        console.ModMemory[1].Should().Be(0);
    }

    [Test]
    public void chosen_version_should_use_the_library_of_the_main_folder()
    {
        // Arrange
        var game = Directory.CreateTempSubdirectory();
        var library = BuildMod("patch", 9);
        var root = InstallLibrary(game, "patch", library);
        Directory.CreateDirectory(Path.Combine(root, "patch-raw"));
        File.WriteAllText(Path.Combine(game.FullName, "trusted-mods.txt"), Convert.ToHexStringLower(SHA256.HashData(library)));
        var console = CreateConsole();

        // Act
        var installed = new ModLoader(typeof(ModTests).Assembly).Install(console, root, "patch-raw");
        game.Delete(true);

        // Assert
        installed.Should().Equal("patch-raw");
        console.ModMemory[2].Should().Be((byte)"patch-raw".Length);
    }

    [Test]
    public void chosen_version_without_a_running_mod_should_be_an_error()
    {
        // Arrange
        var game = Directory.CreateTempSubdirectory();
        var root = Path.Combine(game.FullName, "mods");
        Directory.CreateDirectory(Path.Combine(root, "patch-raw"));

        // Act
        var install = () => new ModLoader(typeof(ModTests).Assembly).Install(CreateConsole(), root, "patch-raw");

        // Assert
        install.Should().Throw<ArgumentException>().WithMessage("*patch-raw*");
        game.Delete(true);
    }

    [Test]
    public void game_code_should_read_and_write_mod_memory()
    {
        // Arrange
        var console = CreateConsole();
        console.ModMemory[5] = 0x5A;
        uint[] program = [0x80850005, 0x00000000, 0xA0850006, 0x03E00008, 0x00000000];
        for (var index = 0; index < program.Length; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(console.Memory[(0x1000 + index * 4)..], program[index]);
        }

        console.Cpu.ProgramCounter = 0x80001000;
        console.Cpu.A0 = Ps1Console.ModMemoryAddress;

        // Act
        console.Step();

        // Assert
        console.Cpu.A1.Should().Be(0x5A);
        console.ModMemory[6].Should().Be(0x5A);
    }

    [Test]
    public void mods_should_load_only_when_their_folder_exists()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var loader = new ModLoader(typeof(ModTests).Assembly);
        var without = CreateConsole();
        var with = CreateConsole();

        // Act
        var before = loader.Install(without, root.FullName);
        Directory.CreateDirectory(Path.Combine(root.FullName, "sample"));
        File.WriteAllText(Path.Combine(root.FullName, "sample", "value.txt"), "7");
        var after = loader.Install(with, root.FullName);
        root.Delete(true);

        // Assert
        before.Should().BeEmpty();
        without.ModMemory[0].Should().Be(0);
        after.Should().Equal("sample");
        with.ModMemory[0].Should().Be(7);
    }

    [Test]
    public void chosen_mod_version_should_replace_the_default_folder()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        foreach (var (folder, value) in new[] { ("sample", "7"), ("sample-long", "9") })
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, folder));
            File.WriteAllText(Path.Combine(root.FullName, folder, "value.txt"), value);
        }

        var loader = new ModLoader(typeof(ModTests).Assembly);
        var console = CreateConsole();

        // Act
        var installed = loader.Install(console, root.FullName, "sample-long");
        var missing = () => loader.Install(CreateConsole(), root.FullName, "sample-short");

        // Assert
        installed.Should().Equal("sample-long");
        console.ModMemory[0].Should().Be(9);
        missing.Should().Throw<ArgumentException>().WithMessage("*sample-short*");
        root.Delete(true);
    }

    [Test]
    public void release_script_should_parse_and_show_its_settings()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var script = Path.Combine(folder.FullName, "command.release.sh");
        using var stream = typeof(Ps1Recompiler.Cli.Ps1Command).Assembly.GetManifestResourceStream("command.release.sh");
        using (var file = File.Create(script))
        {
            stream!.CopyTo(file);
        }

        File.WriteAllText(Path.Combine(folder.FullName, "command.release.settings"), "target_folder=\"D:/games/one\"\n");

        // Act
        using var process = Process.Start(new ProcessStartInfo("bash", [script, "show"]) { RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        folder.Delete(true);

        // Assert
        process.ExitCode.Should().Be(0);
        output.Should().Contain("D:/games/one").And.Contain("win-x64");
    }

    [Test]
    public void mod_release_script_should_install_only_where_a_game_is()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var script = Path.Combine(folder.FullName, "command.release.sh");
        File.Copy(ModReleaseScript(), script);
        File.WriteAllText(Path.Combine(folder.FullName, "Patch.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(folder.FullName, "command.release.settings"), "target_runtime=\"linux-x64\"\nmod_name=\"patch\"\n");
        foreach (var name in new[] { "mods/patch", "mods/patch-raw", "empty", "game" })
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, name));
        }

        File.WriteAllText(Path.Combine(folder.FullName, "mods/patch/text.txt"), "one");
        File.WriteAllText(Path.Combine(folder.FullName, "mods/patch-raw/text.txt"), "two");
        File.WriteAllText(Path.Combine(folder.FullName, "game/Game.dll"), "");
        var game = Path.Combine(folder.FullName, "game");

        // Act
        var empty = RunScript(script, "--folder", Path.Combine(folder.FullName, "empty"));
        var first = RunScript(script, "--folder", game);
        var library = File.ReadAllBytes(Path.Combine(game, "mods/patch/Patch.dll"));
        var trust = File.ReadAllLines(Path.Combine(game, "trusted-mods.txt"));
        File.WriteAllText(Path.Combine(game, "mods/patch/text.txt"), "edited");
        var edited = RunScript(script, "--folder", game);
        var kept = File.ReadAllText(Path.Combine(game, "mods/patch/text.txt"));
        var forced = RunScript(script, "--folder", game, "--force");
        var replaced = File.ReadAllText(Path.Combine(game, "mods/patch/text.txt"));
        var launcher = File.Exists(Path.Combine(game, "play-patch-raw.sh"));
        folder.Delete(true);

        // Assert
        (empty, first, edited, forced).Should().Be((1, 0, 1, 0));
        trust.Should().Equal(Convert.ToHexStringLower(SHA256.HashData(library)));
        kept.Should().Be("edited");
        replaced.Should().Be("one");
        launcher.Should().BeTrue();
    }

    private string ModReleaseScript([CallerFilePath] string source = "")
    {
        return Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src", "Ps1Recompiler.Cli", "ModCommands", "command.release.sh");
    }

    private int RunScript(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo("bash", [script, .. arguments]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        return process.ExitCode;
    }
}
