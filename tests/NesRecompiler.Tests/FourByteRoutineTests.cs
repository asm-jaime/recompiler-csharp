using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void four_byte_call_should_recheck_the_current_target_on_return_from_a_nested_call()
    {
        // Arrange
        var bytes = new byte[0x80];
        Convert.FromHexString("A9208D4003A9508D4103A9808D4203A9608D430320400385214C1980").CopyTo(bytes, 0);
        Convert.FromHexString("A9708D410320400360").CopyTo(bytes, 0x50);
        Convert.FromHexString("A94460").CopyTo(bytes, 0x70);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0343\t00003\tReturnFromSubroutine\t0340\t2\tRAM"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x44));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            var modified = AtCopiedEntry(cartridge, program);
            for (var step = 0; step < 7; step++)
            {
                program.Step(modified.Cpu);
            }
            Assert.That(modified.Cpu.ProgramCounter, Is.EqualTo(0x0343));
            modified.Write(0x341, 0x71);
            var cycles = modified.Cycles;
            Assert.That(() => program.Step(modified.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0343"));
            Assert.That(modified.Cycles, Is.EqualTo(cycles));
        }
        var unknown = AtCopiedEntry(cartridge, generated);
        unknown.Write(0x341, 0x71);
        Assert.That(() => generated.Step(unknown.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
    }

    [Test]
    public void four_byte_routines_should_keep_indexed_reads_and_distinguish_writes_at_the_same_entry()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A9BD8D4003A9FF8D4103A9018D4203A9608D4303A9318D0002A2012040038521" +
            "A98D8D4003A943204003A9EE8D40032040034C3280"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var generated = CompileGameSources(new ProjectSource().Write(game, cartridge, map));

        // Assert
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            var accesses = new List<BusAccess>();
            console.Cpu.BusAccessed += accesses.Add;
            program.Step(console.Cpu);
            Assert.That(accesses.Select(access => access.Address), Is.EqualTo(new ushort[] { 0x340, 0x341, 0x342, 0x100, 0x200 }));
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x31));
            Assert.That(accesses.Where(access => access is { Kind: BusAccessKind.Write, Address: 0x1FF })
                .Select(access => access.Value), Is.EqualTo(new byte[] { 0x43, 0x43, 0x44 }));
        }
    }

    [Test]
    public void four_byte_cartridge_load_should_require_written_bytes_and_guard_the_last_byte_of_ram()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x10;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A9AD8DFC7FA9008DFD7FA9808DFE7FA9608DFF7F20FC7F85214C1980").CopyTo(image.Bytes, 16);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("7FFC\t00000\tLoadAccumulatorAbsolute\t7FFC\t1\tWRAM"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0xA9));
        }
    }

    [Test]
    public void four_byte_discovery_should_reject_unwritten_operands_device_accesses_and_missing_returns()
    {
        // Arrange
        foreach (var body in new[] { "A9AD8D4003", "A9208D4003A9008D4103A9608D4203", "A98D8D4003A9008D4103A9208D4203",
            "A9AD8D4003A9008D4103A9808D4203A9EA8D43034C4003" })
        {
            var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(body + "A9608D43034C4003"));
            var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
            var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
            var console = AtCopiedEntry(cartridge, trace);
            var cycles = console.Cycles;

            // Act
            Action enter = () => trace.Step(console.Cpu);

            // Assert
            Assert.That(enter, Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
        }
    }
}
