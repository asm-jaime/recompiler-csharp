using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void cartridge_ram_reader_should_guard_observed_zero_page_pointers_and_preserve_indexed_bus_reads()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x10;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A9B18DFD7FA9FF8DFE7FA9608DFF7FA9FF85FFA9018500A9048510A9008511" +
            "A9768D0002A9668505A00120FD7F8521A9108DFE7F20FD7F85224C3980").CopyTo(image.Bytes, 16);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"].Split(Environment.NewLine).Count(row => row.StartsWith("7FFD\t")), Is.EqualTo(2));
        Assert.That(files.ContainsKey("ram-video.tsv"), Is.False);
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            for (var step = 0; step < 20; step++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x7FFD));
            var reads = new List<ushort>();
            console.Cpu.BusAccessed += access => reads.Add(access.Address);
            program.Step(console.Cpu);
            Assert.That(reads, Is.EqualTo(new ushort[] { 0x7FFD, 0x7FFE, 0x00FF, 0x0000, 0x0100, 0x0200 }));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x7FFF));
            console.Write(0x7FFD, 0xEA);
            var cycles = console.Cycles;
            Assert.That(() => program.Step(console.Cpu), Throws.InvalidOperationException.With.Message.Contains("$7FFF"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
            console.Write(0x7FFD, 0xB1);
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x76));
            Assert.That(console.Peek(0x22), Is.EqualTo(0x66));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
        var unknown = DendyConsole.PowerOn(cartridge);
        for (var step = 0; step < 20; step++)
        {
            generated.Step(unknown.Cpu);
        }
        unknown.Write(0x7FFE, 0x0F);
        var before = unknown.Cycles;
        Assert.That(() => generated.Step(unknown.Cpu), Throws.InvalidOperationException.With.Message.Contains("$7FFD"));
        Assert.That(unknown.Cycles, Is.EqualTo(before));
    }

    [Test]
    public void supplemental_ram_trace_should_compile_two_controller_selected_copies_without_changing_primary_visits()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[16 + 0x3FFD] = 0x80;
        Convert.FromHexString("A9018D16404A8D1640AD16402901F004A205D002A200A000BD3080994003E8C8C005D0F42040034C2780")
            .CopyTo(image.Bytes, 16);
        Convert.FromHexString("A922852160A944852160").CopyTo(image.Bytes, 16 + 0x30);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);
        map.Run(trace, 1, []);
        var primary = new ProjectSource().Write(game, cartridge, map);

        // Act
        map.RunRamTrace(trace, 1, new Dictionary<int, byte> { [1] = 1 });
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);
        var pressed = DendyConsole.PowerOn(cartridge);
        pressed.PlayerOne = 1;
        pressed.RunFrame(generated);
        var idle = DendyConsole.PowerOn(cartridge);
        idle.RunFrame(generated);

        // Assert
        Assert.That(pressed.Peek(0x21), Is.EqualTo(0x44));
        Assert.That(idle.Peek(0x21), Is.EqualTo(0x22));
        Assert.That(files["recovery.tsv"], Is.EqualTo(primary["recovery.tsv"]));
        Assert.That(files["ram-code.tsv"], Does.Contain("0340\t00030\tLoadAccumulatorImmediate\t0340\t1")
            .And.Contain("0340\t00035\tLoadAccumulatorImmediate\t0340\t0"));
        Assert.That(files["ram-traces.tsv"], Does.Contain("1\t0340\tPRG\t00035\t1"));
    }

    [Test]
    public void copied_branch_should_reject_a_target_inside_an_operand_before_fetching_the_entry()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A206BD11809D4003CA10F72040034C0E80A521F001A96060"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var console = DendyConsole.PowerOn(cartridge);
        for (var step = 0; step < 30; step++)
        {
            trace.Step(console.Cpu);
        }
        var cycles = console.Cycles;

        // Act
        Action enter = () => trace.Step(console.Cpu);

        // Assert
        Assert.That(enter, Throws.InvalidOperationException.With.Message.Contains("$0340"));
        Assert.That(console.Cycles, Is.EqualTo(cycles));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0340));
    }

    [Test]
    public void copied_jump_should_reach_a_block_that_only_the_jump_targets_inside_a_branch()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A20DBD11809D4003CA10F72040034C0E80A521F0074C480302A91160A92260"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0348\t00019\tLoadAccumulatorImmediate\t0340\t0"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x21, 1);
            console.RunFrame(program);
            Assert.That(console.Cpu.State.Accumulator, Is.EqualTo(0x11));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x800E));
        }
    }

    [Test]
    public void copied_branch_should_skip_embedded_data_between_two_return_paths()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A20ABD11809D4003CA10F72040034C0E80A521F004A9226002A94460"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Not.Contain("0347\t").And.Contain("0348\t00019\tLoadAccumulatorImmediate"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Cpu.State.Accumulator, Is.EqualTo(0x44));
            var other = DendyConsole.PowerOn(cartridge);
            other.Write(0x21, 1);
            other.RunFrame(program);
            Assert.That(other.Cpu.State.Accumulator, Is.EqualTo(0x22));
        }
    }

    [Test]
    public void copied_branch_should_follow_both_paths_past_an_internal_jump_and_rejoin()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A20DBD11809D4003CA10F72040034C0E80A521F005A9224C4B03A944852260"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0346\t00017\tJumpAbsolute\t0340\t0"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x22), Is.EqualTo(0x44));
            var other = DendyConsole.PowerOn(cartridge);
            other.Write(0x21, 1);
            other.RunFrame(program);
            Assert.That(other.Peek(0x22), Is.EqualTo(0x22));
            Assert.That(other.Cpu.ProgramCounter, Is.EqualTo(0x800E));
            Assert.That(other.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
    }

    [Test]
    public void copied_call_should_preserve_the_return_stack_across_a_tail_jump_to_another_copy()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A20FBD11809D4003CA10F72040034C0E80A9032046036085214C4B03A946852260"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0342\t00013\tJumpToSubroutine")
            .And.Contain("0348\t00019\tJumpAbsolute").And.Contain("034B\t0001C\tLoadAccumulatorImmediate"));
        Assert.That(files.ContainsKey("ram-jumps.tsv"), Is.False);
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var returns = new List<byte>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Read && access.Address is >= 0x01FA and <= 0x01FD)
                {
                    returns.Add(access.Value);
                }
            };
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(3));
            Assert.That(console.Peek(0x22), Is.EqualTo(0x46));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x800E));
            Assert.That(returns, Is.EqualTo(new byte[] { 0, 0, 0x44, 0x03, 0x03, 0x0D, 0x80 }));
        }
    }

    [Test]
    public void copied_chr_code_should_compile_the_buffered_ppu_bytes_and_report_the_character_offset()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[16 + 0x3FFD] = 0x80;
        Convert.FromHexString("A9008D0620A9288D0620AD0720A200AD07209D4003E8E005D0F52040034C1D80")
            .CopyTo(image.Bytes, 16);
        Convert.FromHexString("A936852160").CopyTo(image.Bytes, 16 + 0x4000 + 0x28);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0342\t0002A\tStoreAccumulatorZeroPage\t0340\t1\tCHR"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x36));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x801D));
        }
    }

    [Test]
    public void copied_bank_switch_should_follow_the_reset_vector_from_the_new_mapping()
    {
        // Arrange
        var image = new NromImage(4);
        image.Bytes[6] = 0x70;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A207BD20809D4003CA10F74C4003").CopyTo(image.Bytes, 16);
        Convert.FromHexString("A9018D00806CFCFF").CopyTo(image.Bytes, 16 + 0x20);
        Convert.FromHexString("A97B85214C2481").CopyTo(image.Bytes, 16 + 0x8120);
        Convert.FromHexString("2081").CopyTo(image.Bytes, 16 + 0xFFFC);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-jumps.tsv"], Does.Contain("0345\t8120\t08120\t1"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var reads = new List<byte>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address is 0xFFFC or 0xFFFD)
                {
                    reads.Add(access.Value);
                }
            };
            console.RunFrame(program);
            Assert.That(reads, Is.EqualTo(new byte[] { 0x20, 0x81 }));
            Assert.That(console.Peek(0x21), Is.EqualTo(0x7B));
        }
    }

    [Test]
    public void copied_self_jump_should_wait_in_ram_and_resume_after_a_frame_interrupt()
    {
        // Arrange
        var image = new NromImage();
        Convert.FromHexString("A202BD11809D4003CA10F74C4003EAEAEA4C4003").CopyTo(image.Bytes, 16);
        Convert.FromHexString("A94B852240").CopyTo(image.Bytes, 16 + 0x20);
        Convert.FromHexString("20800080").CopyTo(image.Bytes, 16 + 0x3FFA);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0340\t0000B\tJumpAbsolute"));
        Assert.That(files.ContainsKey("ram-jumps.tsv"), Is.False);
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0340));
            Assert.That(console.Peek(0x22), Is.Zero);
            console.Write(0x2000, 0x80);
            console.RunFrame(program);
            Assert.That(console.Peek(0x22), Is.EqualTo(0x4B));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0340));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
    }

    [Test]
    public void copied_status_loop_should_preserve_bus_reads_branch_timing_and_the_return()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A205BD11809D4003CA10F72040034C0E802C022010FB60"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 2, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0340\t00011\tTestBits").And.Contain("0345\t00016\tReturnFromSubroutine"));
        Assert.That(files["Recompiled/Ram.cs"], Does.Contain("machine.BranchIfPositive(0xFB)"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var reads = new List<long>();
            var visits = new List<RuleVisit>();
            console.Cpu.RuleCompleted += visits.Add;
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address == 0x2002)
                {
                    reads.Add(console.Cycles);
                }
            };
            console.RunFrame(program);
            console.RunFrame(program);
            Assert.That(reads.Take(3), Is.EqualTo(new[] { 102, 109, 116 }));
            Assert.That(reads.Last(), Is.InRange(27393, 27399));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x800E));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            Assert.That(visits.Count(visit => visit.Execution == "RAM copy"), Is.EqualTo(2 * reads.Count + 1));
        }
    }

    [Test]
    public void copied_bank_store_should_dummy_read_then_resume_in_the_selected_bank()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x20;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A204BD20809D4003CA10F7A90120400300FF").CopyTo(image.Bytes, 16);
        Convert.FromHexString("AA9D108060").CopyTo(image.Bytes, 16 + 0x20);
        Convert.FromHexString("A94285214C1480").CopyTo(image.Bytes, 16 + 0x4010);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("0341\t00021\tStoreAccumulator"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var bus = new List<BusAccess>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address == 0x8011)
                {
                    bus.Add(access with { Cycle = console.Cycles });
                }
            };
            console.RunFrame(program);
            Assert.That(bus, Is.EqualTo(new[]
            {
                new BusAccess(92, BusAccessKind.Read, 0x8011, 0xFF),
                new BusAccess(93, BusAccessKind.Write, 0x8011, 1),
                new BusAccess(101, BusAccessKind.Read, 0x8011, 0x42)
            }));
            Assert.That(console.Peek(0x21), Is.EqualTo(0x42));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8014));
        }
    }

    [Test]
    public void copied_loop_should_stop_before_fetch_if_its_branch_or_return_has_changed()
    {
        // Arrange
        var cartridge = new InstructionFixture().Cartridge(Convert.FromHexString(
            "A205BD11809D4003CA10F72040034C0E802C022010FB60"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);
        map.Run(trace, 2, []);
        var generated = CompileGameSources(new ProjectSource().Write(game, cartridge, map));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            for (var step = 0; step < 27; step++)
            {
                program.Step(console.Cpu);
            }
            console.Write(0x0345, 0xEA);
            var cycles = console.Cycles;

            // Act
            Action resume = () => program.Step(console.Cpu);

            // Assert
            Assert.That(resume, Throws.InvalidOperationException.With.Message.Contains("$0343"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
        }
    }
}
