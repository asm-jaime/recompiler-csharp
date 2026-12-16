using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void ram_sound_routine_should_read_each_live_port_and_step_the_return_separately()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A98D8D4003A90C8D4103A9408D4203A9608D4303A93720400BA9088D4103A99720400B4C2380"));
        var compilation = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, compilation.Instructions);
        var pages = new SourceCompiler().Compile(compilation.Source);
        var map = new ExecutionMap(cartridge, compilation.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        foreach (var program in new[] { trace, pages, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.BusAccessed += access => bus.Add(access with { Cycle = console.Cycles });
            console.Cpu.RuleCompleted += visits.Add;
            for (var step = 0; step < 11; step++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0B43));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFB));
            Assert.That(console.Cycles, Is.EqualTo(43));
            program.Step(console.Cpu);
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8019));
            Assert.That(console.Cycles, Is.EqualTo(49));
            for (var step = 0; step < 6; step++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8023));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            Assert.That(console.Cycles, Is.EqualTo(73));
            Assert.That(bus.Where(access => access.Address is >= 0x4000 and <= 0x4017),
                Is.EqualTo(new[] { new BusAccess(43, BusAccessKind.Write, 0x400C, 0x37),
                    new BusAccess(67, BusAccessKind.Write, 0x4008, 0x97) }));
            Assert.That(bus.Where(access => access.Address == 0x0B41).Select(access => access.Value),
                Is.EqualTo(new byte[] { 0x0C, 0x08 }));
            Assert.That(visits.Select(visit => visit.Execution),
                Is.EqualTo(new[] { "RAM audio write", "RAM return", "RAM audio write", "RAM return" }));
        }
        Assert.That(files["ram-audio.tsv"], Does.Contain("0B40\t400C\t1").And.Contain("0B40\t4008\t1"));
        Assert.That(files.ContainsKey("ram-jumps.tsv"), Is.False);
    }

    [Test]
    public void ram_sound_routine_should_reject_an_unrelated_store_or_changed_return_before_writing()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString("4C4003"));
        var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge, forTrace: true).Source);
        foreach (var (port, exit) in new (ushort, byte)[] { (0x4000, 0xEA), (0x4014, 0x60), (0x2000, 0x60) })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x340, 0x8D);
            console.Write(0x341, (byte)port);
            console.Write(0x342, (byte)(port >> 8));
            console.Write(0x343, exit);
            program.Step(console.Cpu);
            var cycles = console.Cycles;

            // Act
            Action call = () => program.Step(console.Cpu);

            // Assert
            Assert.That(call, Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void cartridge_ram_audio_should_track_rewritten_ports_in_trace_and_generated_game()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x10;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A98D8DFC7FA90C8DFD7FA9408DFE7FA9608DFF7FA93720FC7FA9088DFD7FA99720FC7F4C2380")
            .CopyTo(image.Bytes, 16);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, compilation.Instructions);
        var map = new ExecutionMap(cartridge, compilation.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-audio.tsv"], Does.Contain("7FFC\t400C\t1").And.Contain("7FFC\t4008\t1"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var writes = new List<BusAccess>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Write && access.Address is >= 0x4000 and < 0x4018)
                {
                    writes.Add(access with { Cycle = console.Cycles });
                }
            };
            console.RunFrame(program);
            Assert.That(writes, Is.EqualTo(new[] { new BusAccess(43, BusAccessKind.Write, 0x400C, 0x37),
                new BusAccess(67, BusAccessKind.Write, 0x4008, 0x97) }));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
    }
}
