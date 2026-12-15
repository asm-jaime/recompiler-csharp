using System.Text.Json;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void nes_host_should_bind_an_approved_amount_modifier_to_the_timed_game()
    {
        // Arrange
        var cartridge = Cartridge("a5 20 18 69 02 85 20 4c 07 80");
        var files = Trace(cartridge, 1);
        var program = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var root = Directory.CreateTempSubdirectory();
        var profile = new { target = "amount.ram-20.u8.add-2/1" };
        var profiles = new Dictionary<string, object> { [cartridge.ImageSha256.ToLowerInvariant()] = profile };
        var manifest = new { contract = "retro.gameplay/1", id = "double", operation = "Multiply", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), "public override long Multiply(uint original) => 2;");

        // Act
        new GameMods().Install(root.FullName, console, program);
        console.RunFrame(program);
        var clean = DendyConsole.PowerOn(cartridge);
        clean.RunFrame(CompileGameSources(files));

        // Assert
        Assert.That(clean.Peek(0x20), Is.EqualTo(2));
        Assert.That(console.Peek(0x20), Is.EqualTo(4));
        Assert.That(files["Rules/Amounts/AmountRules.cs"], Does.Contain(profile.target));
        root.Delete(true);
    }
}
