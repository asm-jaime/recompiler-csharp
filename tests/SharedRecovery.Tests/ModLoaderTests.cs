using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Retro.Modding;

namespace SharedRecovery.Tests;

public sealed class ModLoaderTests
{
    [Test]
    public void loader_should_bind_approved_dlls_to_verified_capabilities_before_running_any_mod_code()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var folder = root.CreateSubdirectory("mods").FullName;
        var marker = Path.Combine(root.FullName, "calls");
        var first = Path.Combine(folder, "z");
        var second = Path.Combine(folder, "a");
        var extra = Compile(first, "public override long Add(uint original) => 1;");
        var twice = Compile(second, "public override long Multiply(uint original) => 2;");
        var approvals = Path.Combine(root.FullName, "trusted-mods.txt");
        void Manifest(string path, string id, string operation, string contract = "retro.gameplay/1")
        {
            var profile = new { target = "speed/1", settings = marker };
            var profiles = new { nes = profile, genesis = profile };
            File.WriteAllText(path + ".json", JsonSerializer.Serialize(new { contract, id, operation, profiles }));
        }
        Manifest(first, "plus", "Add");
        Manifest(second, "twice", "Multiply");
        var capabilities = new Dictionary<string, Capability> { ["speed/1"] = Capability.Amount };
        var loader = new ModLoader();
        ModPlan Load(string image) => loader.Load(root.FullName, image, capabilities);

        // Act
        File.WriteAllLines(approvals, [twice]);
        var trust = Assert.Throws<InvalidDataException>(() => Load("nes"));
        File.WriteAllLines(approvals, [extra, twice]);
        var wrong = Assert.Throws<InvalidDataException>(() => Load("another"));
        Manifest(first, "plus", "Add", "retro.gameplay/99");
        var version = Assert.Throws<InvalidDataException>(() => Load("nes"));
        Manifest(first, "plus", "Restrict");
        var kind = Assert.Throws<InvalidDataException>(() => Load("nes"));
        Manifest(first, "plus", "Add");
        var missing = Assert.Throws<InvalidDataException>(() =>
            loader.Load(root.FullName, "nes", new Dictionary<string, Capability>()));
        var premature = File.Exists(marker);
        var nes = Load("nes");
        foreach (var extension in new[] { ".json", ".dll" })
        {
            File.Move(first + extension, Path.Combine(folder, "0" + extension));
        }
        var genesis = Load("genesis");

        // Assert
        Assert.That(trust!.Message, Does.Contain("SHA-256"));
        Assert.That(wrong!.Message, Does.Contain("another"));
        Assert.That(version!.Message, Does.Contain("retro.gameplay/99"));
        Assert.That(kind!.Message, Does.Contain("Restrict").And.Contain("speed/1"));
        Assert.That(missing!.Message, Does.Contain("plus").Or.Contain("twice"));
        Assert.That(missing.Message, Does.Contain("speed/1"));
        Assert.That(premature, Is.False);
        Assert.That(File.ReadAllText(marker), Is.EqualTo("xxxx"));
        Assert.That(nes.Amount("speed/1", 2, 255), Is.EqualTo(6));
        Assert.That(genesis.Amount("speed/1", 2, 255), Is.EqualTo(6));
        root.Delete(true);
    }

    private string Compile(string path, string method)
    {
        var references = new[] { typeof(object).Assembly, Assembly.Load("System.Runtime"), typeof(Modifier).Assembly }
            .Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var code = $$"""
            public sealed class Gameplay : Retro.Modding.Modifier
            {
                public Gameplay(string settings)
                {
                    System.IO.File.AppendAllText(settings, "x");
                }

                {{method}}
            }
            """;
        var compilation = CSharpCompilation.Create(Path.GetFileName(path), [CSharpSyntaxTree.ParseText(code)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.That(result.Success, Is.True, string.Join("\n", result.Diagnostics));
        var bytes = stream.ToArray();
        File.WriteAllBytes(path + ".dll", bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
}
