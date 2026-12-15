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
    public void loader_should_identify_invalid_manifest_shapes_and_missing_files_before_play()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var folder = root.CreateSubdirectory("mods");
        var path = Path.Combine(folder.FullName, "change.json");
        var targets = new Dictionary<string, Capability> { ["speed/1"] = Capability.Amount };
        var loader = new ModLoader();
        string Failure(string json)
        {
            File.WriteAllText(path, json);
            return Assert.Throws<InvalidDataException>(() => loader.Load(root.FullName, "image", targets))!.Message;
        }
        var profile = new { image = new { target = "speed/1" } };
        var change = new { contract = ModLoader.Contract, id = "extra", operation = "Add", profiles = profile };

        // Act
        var array = Failure("[]");
        var number = Failure("""{"contract": 4}""");
        var truncated = Failure("""{"contract":"retro.gameplay/1" """);
        var dependency = Failure(JsonSerializer.Serialize(new
        {
            change.contract, change.id, change.operation, change.profiles, requires = new string?[] { null }
        }));
        var missing = Failure(JsonSerializer.Serialize(change));
        File.WriteAllText(path, """{"contract":"nes.gameplay/1"}""");
        var legacy = loader.Load(root.FullName, "image", targets);
        root.Delete(true);

        // Assert
        Assert.That(array, Does.Contain("change.json").And.Contain("object"));
        Assert.That(number, Does.Contain("change.json").And.Contain("contract"));
        Assert.That(truncated, Does.Contain("change.json").And.Contain("JSON"));
        Assert.That(dependency, Does.Contain("extra").And.Contain("requires"));
        Assert.That(missing, Does.Contain("extra").And.Contain("speed/1").And.Contain("change.dll"));
        Assert.That(legacy.Amount("speed/1", 2, 255), Is.EqualTo(2));
    }

    [Test]
    public void loader_should_verify_every_declared_override_before_constructing_the_first_modifier()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory();
        var folder = root.CreateSubdirectory("mods").FullName;
        var marker = Path.Combine(root.FullName, "calls");
        string Install(string id, string target, string operation, string method)
        {
            var path = Path.Combine(folder, id);
            var profiles = new { image = new { target, settings = marker } };
            var manifest = new { contract = ModLoader.Contract, id, operation, profiles };
            File.WriteAllText(path + ".json", JsonSerializer.Serialize(manifest));
            return Compile(path, method);
        }
        var extra = Install("a", "speed/1", "Add", "public override long Add(uint original) => 1;");
        var wrong = Install("b", "choice/1", "Replace", "public override uint Replace(uint original) => 2;");
        var approvals = Path.Combine(root.FullName, "trusted-mods.txt");
        File.WriteAllLines(approvals, [extra, wrong]);
        var targets = new Dictionary<string, Capability>
        {
            ["speed/1"] = Capability.Amount,
            ["choice/1"] = Capability.ReturnedAction
        };
        void Load() => new ModLoader().Load(root.FullName, "image", targets);

        // Act
        var missing = Assert.Throws<InvalidDataException>(Load);
        var hidden = Install("b", "speed/1", "Multiply", "public new long Multiply(uint original) => 2;");
        File.WriteAllLines(approvals, [extra, hidden]);
        var shadowed = Assert.Throws<InvalidDataException>(Load);

        // Assert
        Assert.That(missing!.Message, Does.Contain("b").And.Contain("choice/1").And.Contain("ChooseAction"));
        Assert.That(shadowed!.Message, Does.Contain("speed/1").And.Contain("override").And.Contain("Multiply"));
        Assert.That(File.Exists(marker), Is.False);
        root.Delete(true);
    }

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
