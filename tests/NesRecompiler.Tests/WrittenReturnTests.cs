using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void written_call_should_read_an_inline_ram_pointer_without_executing_its_zero_low_byte()
    {
        // Arrange
        var bytes = new byte[0xA0];
        Convert.FromHexString("A9208D4003A9808D41038D4203A9008D4303A9058D4403A9608D4503" +
            "A9478D00052040034C2480").CopyTo(bytes, 0);
        Convert.FromHexString("BAAD43038500AD44038501A000B1008521FE0101FE010160").CopyTo(bytes, 0x80);
        var cartridge = new InstructionFixture().Cartridge(bytes);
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
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x47));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            var modified = AtCopiedEntry(cartridge, program);
            modified.Write(0x343, 0x01);
            var cycles = modified.Cycles;
            Assert.That(() => program.Step(modified.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(modified.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void written_call_should_keep_a_normal_return_when_following_bytes_look_like_an_inline_pointer()
    {
        // Arrange
        var bytes = new byte[0x81];
        Convert.FromHexString("A9208D4003A9808D41038D42038D4403A9608D43038D450320400385214C1D80").CopyTo(bytes, 0);
        bytes[0x80] = 0x60;
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var generated = CompileGameSources(new ProjectSource().Write(game, cartridge, map));

        // Assert
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x60));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
    }

    [Test]
    public void written_call_should_skip_inline_pointer_bytes_only_when_the_callee_advances_the_stack_return()
    {
        // Arrange
        var bytes = new byte[0xA0];
        Convert.FromHexString("A9208D4003A9808D41038D4203A9F08D4303A9808D4403A9608D4503" +
            "204003A9608D43032040034C2780").CopyTo(bytes, 0);
        Convert.FromHexString("BAAD43038521FE0101FE010160").CopyTo(bytes, 0x80);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        var rows = files["ram-code.tsv"].Split(Environment.NewLine).Skip(1).ToArray();
        Assert.That(rows.Count(row => row.StartsWith("0340\t00000\tJumpToSubroutine\t0340\t1\tRAM")), Is.EqualTo(2));
        Assert.That(rows.Count(row => row.StartsWith("0345\t00005\tReturnFromSubroutine\t0340\t1\tRAM")), Is.EqualTo(2));
        Assert.That(rows.Length, Is.EqualTo(4));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            var writes = new List<BusAccess>();
            console.Cpu.BusAccessed += writes.Add;
            console.RunFrame(program);
            Assert.That(writes.Where(access => access is { Address: 0x21, Kind: BusAccessKind.Write })
                .Select(access => access.Value), Is.EqualTo(new byte[] { 0xF0, 0x60 }));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            var modified = AtCopiedEntry(cartridge, program);
            for (var step = 0; step < 7; step++)
            {
                program.Step(modified.Cpu);
            }
            Assert.That(modified.Cpu.ProgramCounter, Is.EqualTo(0x0345));
            modified.Write(0x344, 0x81);
            var cycles = modified.Cycles;
            Assert.That(() => program.Step(modified.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0345"));
            Assert.That(modified.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void written_return_should_require_a_cpu_write_and_a_direct_call_from_prg()
    {
        // Arrange
        foreach (var code in new[] { "204003", "A9608D40034C4003" })
        {
            var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(code));
            var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
            var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x0340, 0x60);
            var cycles = console.Cycles;
            while (console.Cpu.ProgramCounter >= 0x8000 && console.Cycles - cycles < 20)
            {
                trace.Step(console.Cpu);
            }
            cycles = console.Cycles;

            // Act
            Action enter = () => trace.Step(console.Cpu);

            // Assert
            Assert.That(enter, Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void written_return_should_replace_a_ram_jump_and_return_to_the_caller_in_six_cycles()
    {
        // Arrange
        var bytes = new byte[0x41];
        Convert.FromHexString("A94C8D4003A9408D4103A9808D4203204003A9608D400320400385214C1C80").CopyTo(bytes, 0);
        bytes[0x40] = 0x60;
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0340\t00000\tReturnFromSubroutine\t0340\t1\tRAM"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            for (var step = 0; step < 5; step++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0340));
            var accesses = new List<BusAccess>();
            console.Cpu.BusAccessed += accesses.Add;
            var cycles = console.Cycles;
            program.Step(console.Cpu);
            Assert.That(console.Cycles - cycles, Is.EqualTo(6));
            Assert.That(accesses.Select(access => access.Address),
                Is.EqualTo(new ushort[] { 0x340, 0x341, 0x1FB, 0x1FC, 0x1FD, 0x8019 }));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x801A));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x60));
        }
    }

    [Test]
    public void written_return_should_reject_a_changed_opcode_or_stack_before_any_bus_access()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString("A9608D40032040034C0880"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);
        map.Run(trace, 1, []);
        var generated = CompileGameSources(new ProjectSource().Write(game, cartridge, map));

        foreach (var program in new[] { trace, generated })
        {
            foreach (ushort address in new ushort[] { 0x0340, 0x01FC, 0x01FD })
            {
                var console = AtCopiedEntry(cartridge, program);
                console.Write(address, 0xEA);
                var cycles = console.Cycles;

                // Act
                Action enter = () => program.Step(console.Cpu);

                // Assert
                Assert.That(enter, Throws.InvalidOperationException.With.Message.Contains("$0340"));
                Assert.That(console.Cycles, Is.EqualTo(cycles));
            }
        }
    }
}
