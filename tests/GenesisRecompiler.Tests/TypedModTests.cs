using System.Security.Cryptography;
using System.Text.Json;
using GenesisRecompiler.Host;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class TypedModTests
{
    [Test]
    public void genesis_script_should_apply_a_typed_amount_only_after_image_validation_and_allow_bypass()
    {
        // Arrange
        var folder = Directory.CreateTempSubdirectory();
        var rom = new VideoPortProgram().Words(0x3638, 0x9000, 0x5043, 0x31C3, 0x9000, 0x60FE).Build();
        var digest = Convert.ToHexStringLower(SHA1.HashData(rom));
        var source = new RoutineSourceWriter().Write(new GenesisPipeline().Compile(rom), "RecompiledProgram");
        var program = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        RecompiledMachine? running = null;
        var host = new GameHost("Test", digest, machine =>
        {
            running = machine;
            return (IRecompiledProgram)Activator.CreateInstance(program, machine)!;
        }, folder.FullName);
        var script = Path.Combine(folder.FullName, "script.txt");
        var game = Path.Combine(folder.FullName, "game.bin");
        File.WriteAllText(script, "wait 2");
        var profile = new { target = "amount.ram-FF9000.u16.add-8/1" };
        var profiles = new Dictionary<string, object> { [digest] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "double", operation = "Multiply", profiles };
        new TypedPackage().Install(folder, JsonSerializer.Serialize(manifest), "public override long Multiply(uint original) => 2;");
        int Play(params string[] flags) => host.Main(["--script", script, folder.FullName, game, .. flags]);

        // Act
        File.WriteAllBytes(game, [1]);
        var wrong = Play();
        var before = running;
        File.WriteAllBytes(game, rom);
        var normal = Play();
        var changed = running!.DataRegisters[3];
        var bypass = Play("--no-mods");
        var unmodified = running!.DataRegisters[3];
        var original = Play("--original");

        // Assert
        Assert.That(wrong, Is.EqualTo(1));
        Assert.That(before, Is.Null);
        Assert.That(normal, Is.Zero);
        Assert.That(changed, Is.EqualTo(16));
        Assert.That(bypass, Is.Zero);
        Assert.That(unmodified, Is.EqualTo(8));
        Assert.That(original, Is.Zero);
        Assert.That(running!.DataRegisters[3], Is.EqualTo(8));
        folder.Delete(true);
    }

}
