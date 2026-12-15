using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void paired_steps_should_short_circuit_two_independent_range_checks()
    {
        // Arrange
        var cartridge = CheckedActors();
        var files = Trace(cartridge, 1);
        var checks = new List<string>();
        var program = CompileGameSources(files, """
            using NesRecompiler.Runtime;
            using Recovered.Actor_0300_0310;

            public sealed class Caller
            {
                public void Watch(DendyConsole console, System.Action<string> record)
                {
                    var checks = new StepChecks();
                    record(checks.Check(0, () => 0).ToString());
                    record(checks.Check(128, () => throw new System.Exception()).ToString());
                    record(checks.Check(31, () => throw new System.Exception()).ToString());
                    record(checks.Check(32, () => 7).ToString());
                    record(checks.Check(127, () => 8).ToString());
                    record(checks.Check(0, () => 255).ToString());
                }
            }
            """, out var call);

        // Act
        call(DendyConsole.PowerOn(cartridge), checks.Add);
        var first = TryStep(program, cartridge, 31, 0);
        var second = TryStep(program, cartridge, 127, 7);
        var free = TryStep(program, cartridge, 32, 8);
        const string path = "Rules/Actor_0300_0310/StepChecks.cs";
        files[path] = files[path].Replace("value < 32", "value < 33");
        var edited = TryStep(CompileGameSources(files), cartridge, 32, 8);

        // Assert
        Assert.That(checks, Is.EqualTo(new[] { "None", "First", "First", "Second", "None", "Second" }));
        Assert.That(first, Is.EqualTo((0, 0, 0)));
        Assert.That(second, Is.EqualTo((0, 0, 1)));
        Assert.That(free, Is.EqualTo((1, 1, 1)));
        Assert.That(edited, Is.EqualTo((0, 0, 0)));
    }

    private NromCartridge CheckedActors() => Cartridge("""
            a9 20 85 40 a9 08 85 50 a2 01 a0 00
            86 15 20 2c 80 bd 00 03 99 03 02 bd 10 03 99 00 02 c8 c8 c8 c8 ca 10 e8
            a9 02 8d 14 40 4c 29 80
            bd 00 03 18 69 01 85 30 bd 10 03 85 31
            b5 40 30 1c f0 04 c9 20 90 16 b5 50 30 12 f0 04 c9 08 90 0c
            a6 15 a5 30 9d 00 03 a5 31 9d 10 03 60
            """);

    [Test]
    public void range_branch_should_preserve_live_flags_without_a_matching_comparison()
    {
        // Arrange
        var cartridge = CheckedActors();
        var files = Trace(cartridge, 1);
        const string path = "Rules/Actor_0300_0310/StepChecks.cs";
        files[path] = files[path].Replace("value < 32", "value < 33");
        var program = CompileGameSources(files);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        cartridge.ProgramRom.Span.CopyTo(bus.Memory.AsSpan(0x8000));
        var entry = new CpuState(0x8041, 0xFD, 32, 1, 0, 0x25);
        var resumed = new RecompiledMachine(bus, entry);
        var normal = new RecompiledMachine(bus, entry with { ProgramCounter = 0x803F });

        // Act
        program.Step(normal);
        program.Step(resumed);
        program.Step(normal);

        // Assert
        Assert.That(resumed.ProgramCounter, Is.EqualTo(0x8043));
        Assert.That(resumed.Cycles, Is.EqualTo(2));
        Assert.That(resumed.ResumedBranches, Is.EqualTo(1));
        Assert.That(normal.ProgramCounter, Is.EqualTo(0x8059));
        Assert.That(normal.Cycles, Is.EqualTo(5));
        Assert.That(normal.StructuredBranches, Is.EqualTo(1));
    }

    private (int X, int Copy, int Reads) TryStep(IRecompiledProgram program, NromCartridge cartridge, byte first, byte second)
    {
        var console = DendyConsole.PowerOn(cartridge);
        var reads = 0;
        console.FrameStarting += (frame, ram, pads) =>
        {
            ram[0x41] = first;
            ram[0x51] = second;
        };
        console.Cpu.DataRead += address =>
        {
            if (address == 0x51)
            {
                reads++;
            }
        };
        console.RunFrame(program);
        return (console.Peek(0x301), console.Peek(0x203), reads);
    }
}
