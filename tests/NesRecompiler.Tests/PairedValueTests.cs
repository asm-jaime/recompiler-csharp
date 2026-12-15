using System.Text.Json;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void paired_value_should_change_both_stores_once_and_preserve_operand_fetch_and_resume()
    {
        // Arrange
        var cartridge = Cartridge("a9 05 8d 01 03 8d 11 03 4c 08 80");
        var files = Trace(cartridge, 1);
        var program = CompileGameSources(files);
        var root = Directory.CreateTempSubdirectory();
        var profiles = new Dictionary<string, object>
        {
            [cartridge.ImageSha256.ToLowerInvariant()] = new { target = "pair.ram-301-311.u8.value-5/1" }
        };
        var manifest = new { contract = "retro.gameplay/1", id = "supply", operation = "Replace", profiles };
        new TypedPackage().Install(root, JsonSerializer.Serialize(manifest), """
            private uint value = 8;

            public override uint Replace(uint original) => ++value;
            """);
        var console = DendyConsole.PowerOn(cartridge);
        var accesses = new List<BusAccess>();
        console.Cpu.BusAccessed += accesses.Add;
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
        var resumed = new RecompiledMachine(bus, new CpuState(0x8002, 0xFD, 17, 1, 2, 0x24));

        // Act
        new GameMods().Install(root.FullName, console, program);
        program.Step(console.Cpu);
        program.Step(console.Cpu);
        program.Step(console.Cpu);
        program.Step(resumed);
        program.Step(resumed);

        // Assert
        Assert.That(console.Peek(0x301), Is.EqualTo(9));
        Assert.That(console.Peek(0x311), Is.EqualTo(9));
        Assert.That(accesses.Single(access => access.Address == 0x8001).Value, Is.EqualTo(5));
        Assert.That(bus.Memory[0x301], Is.EqualTo(17));
        Assert.That(bus.Memory[0x311], Is.EqualTo(17));
        root.Delete(true);
    }
}
