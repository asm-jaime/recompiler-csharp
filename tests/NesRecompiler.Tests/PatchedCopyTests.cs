using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void copied_indirect_exit_should_read_the_live_internal_pointer_with_page_wrap()
    {
        // Arrange
        var cartridge = PatchedCopy("A9216CFF02", "A9508DFF02A9808D00024C4003");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-jumps.tsv"], Does.Contain("0342\t8050\t00050\t1"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            program.Step(console.Cpu);
            console.Write(0x02FF, 0x54);
            var reads = new List<ushort>();
            console.Cpu.BusAccessed += access => reads.Add(access.Address);
            program.Step(console.Cpu);
            Assert.That(reads, Is.EqualTo(new ushort[] { 0x0342, 0x0343, 0x0344, 0x02FF, 0x0200 }));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8054));
            var invalid = AtCopiedEntry(cartridge, program);
            program.Step(invalid.Cpu);
            invalid.Write(0x0200, 0x20);
            var cycles = invalid.Cycles;
            Assert.That(() => program.Step(invalid.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0342"));
            Assert.That(invalid.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void patched_copy_should_call_only_the_observed_prg_target_of_a_placeholder_and_return_to_ram()
    {
        // Arrange
        var cartridge = PatchedCopy("A910200000852260", "A9508D4303A9808D44032040034C5480", "A97760EA4C5480");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0342\t00042\t0000\t8050\t0340\tPRG"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x22), Is.EqualTo(0x77));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
        var modified = AtCopiedEntry(cartridge, generated);
        modified.Write(0x0343, 0x51);
        var cycles = modified.Cycles;
        Assert.That(() => generated.Step(modified.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
        Assert.That(modified.Cycles, Is.EqualTo(cycles));
    }

    [Test]
    public void patched_copy_should_share_one_mapped_body_across_observed_operands_and_recheck_each_step()
    {
        // Arrange
        var cartridge = PatchedCopy("A900852160", "A2308E4103204003CAD0F74C5080");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var loads = files["ram-code.tsv"].Split(Environment.NewLine)
            .Where(row => row.StartsWith("0340\t")).Select(row => row.Split('\t')).ToArray();

        // Assert
        Assert.That(loads, Has.Length.EqualTo(48));
        Assert.That(loads.Select(row => row[6]).Distinct().Count(), Is.EqualTo(1));
        var generated = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var visits = new List<string>();
        var writes = new List<byte>();
        console.Cpu.RuleCompleted += visit =>
        {
            if (visit.Pc == 0x0340)
            {
                visits.Add(visit.Rule);
            }
        };
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Address: 0x21, Kind: BusAccessKind.Write })
            {
                writes.Add(access.Value);
            }
        };
        console.RunFrame(generated);
        Assert.That(writes, Is.EqualTo(Enumerable.Range(1, 48).Reverse().Select(value => (byte)value)));
        Assert.That(visits, Is.EquivalentTo(loads.Select(row => "RAM_0340_Match_PRG_00040" + row[7])));
        var interrupted = AtCopiedEntry(cartridge, generated);
        generated.Step(interrupted.Cpu);
        interrupted.Write(0x341, 0xFF);
        var cycles = interrupted.Cycles;
        Assert.That(() => generated.Step(interrupted.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0342"));
        Assert.That(interrupted.Cycles, Is.EqualTo(cycles));
    }

    [Test]
    public void patched_copy_should_validate_many_edits_against_the_body_already_executed_on_this_boot()
    {
        // Arrange
        var bytes = new byte[0x600];
        var setup = new List<byte>(Convert.FromHexString("A200BD00859D4003E8D0F7204003"));
        foreach (var value in new byte[] { 0x81, 0x82 })
        {
            for (var index = 0; index < 80; index++)
            {
                setup.AddRange([0xA9, value, 0x8D, (byte)(0x41 + 3 * index), (byte)((0x341 + 3 * index) >> 8)]);
            }
        }
        setup.AddRange(Convert.FromHexString("2040034C0084"));
        setup.CopyTo(bytes);
        Convert.FromHexString("4C0084").CopyTo(bytes, 0x400);
        Convert.FromHexString(string.Concat(Enumerable.Repeat("A900EA", 80)) + "852160").CopyTo(bytes, 0x500);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"].Split(Environment.NewLine), Has.Length.EqualTo(81));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var writes = new List<byte>();
            console.Cpu.BusAccessed += access =>
            {
                if (access is { Address: 0x21, Kind: BusAccessKind.Write })
                {
                    writes.Add(access.Value);
                }
            };
            console.RunFrame(program);
            Assert.That(writes, Is.EqualTo(new byte[] { 0, 0x82 }));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8400));
        }
    }

    [Test]
    public void patched_copy_should_follow_a_second_retargeting_of_the_same_jump_in_one_run()
    {
        // Arrange
        var cartridge = PatchedCopy("A9218521A91085224C4B03", "A9508D4903A9808D4A034C4003",
            "E624A95A8D49034C4003E6244C5C80");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0348\t00048\t034B\t8050")
            .And.Contain("0348\t00048\t034B\t805A"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            Assert.That(console.Peek(0x24), Is.EqualTo(2));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x805C));
        }
    }

    [Test]
    public void patched_copy_should_use_a_new_table_offset_on_the_same_internal_ram_page()
    {
        // Arrange
        var cartridge = PatchedCopy("A001B96003852060", "A9718D43032040034C5080");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0342\t00042\t0360\t0371"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x0372, 0x62);
            console.RunFrame(program);
            Assert.That(console.Peek(0x20), Is.EqualTo(0x62));
        }
    }

    [Test]
    public void patched_copy_should_keep_both_observed_operands_and_guard_each_complete_variant()
    {
        // Arrange
        var cartridge = PatchedCopy("A9008521A91085224C4B03",
            "A9018D16404A8D1640AD1640290109208D4103A9508D4903A9808D4A034C4003");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        map.RunRamTrace(trace, 1, new Dictionary<int, byte> { [1] = 1 });
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0340\t00040\t0000\t0020")
            .And.Contain("0340\t00040\t0000\t0021").And.Contain("0348\t00048\t034B\t8050"));
        Assert.That(files["ram-code.tsv"], Does.Contain("0340\t00040\tLoadAccumulatorImmediate\t0340\t1")
            .And.Contain("0340\t00040\tLoadAccumulatorImmediate\t0340\t0"));
        Assert.That(files["ram-traces.tsv"], Does.Contain("1\t0340\tPRG\t00040\t1"));
        var visits = new HashSet<string>();
        foreach (var buttons in new byte[] { 0, 1 })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.PlayerOne = buttons;
            console.Cpu.RuleCompleted += visit =>
            {
                if (visit.Pc == 0x0340)
                {
                    visits.Add(visit.Rule);
                }
            };
            console.RunFrame(generated);
            Assert.That(console.Peek(0x21), Is.EqualTo(0x20 + buttons));
            Assert.That(console.Peek(0x22), Is.EqualTo(0x10));
            Assert.That(console.Peek(0x23), Is.EqualTo(0x77));
        }
        Assert.That(visits, Has.Count.EqualTo(2));
        foreach (var address in new ushort[] { 0x341, 0x345, 0x349 })
        {
            var console = AtCopiedEntry(cartridge, generated);
            console.Write(address, 0x55);
            var cycles = console.Cycles;
            Assert.That(() => generated.Step(console.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(console.Cycles, Is.EqualTo(cycles));
        }
    }

    [Test]
    public void patched_copy_should_use_the_verified_indexed_prg_operand_and_preserve_page_crossing_reads()
    {
        // Arrange
        var cartridge = PatchedCopy("A201BD00808D072060", "A9FF8D43032040034C5080");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0342\t00042\t8000\t80FF"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtCopiedEntry(cartridge, program);
            var reads = new List<ushort>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Read && access.Address >= 0x8000)
                {
                    reads.Add(access.Address);
                }
            };
            program.Step(console.Cpu);
            program.Step(console.Cpu);
            Assert.That(reads, Is.EqualTo(new ushort[] { 0x8000, 0x8100 }));
        }
        var invalid = AtCopiedEntry(cartridge, generated);
        invalid.Write(0x0344, 0x81);
        var before = invalid.Cycles;
        Assert.That(() => generated.Step(invalid.Cpu), Throws.InvalidOperationException);
        Assert.That(invalid.Cycles, Is.EqualTo(before));
    }

    [Test]
    public void patched_copy_should_execute_relocated_absolute_and_indexed_reads_from_live_ram()
    {
        // Arrange
        var cartridge = PatchedCopy("A001B960818520AD6081852160", "A9038D44038D49032040034C5080");
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-patches.tsv"], Does.Contain("0342\t00042\t8160\t0360")
            .And.Contain("0347\t00047\t8160\t0360"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            console.Write(0x0360, 0x42);
            console.Write(0x0361, 0x69);
            var reads = new List<ushort>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Read && access.Address is 0x0360 or 0x0361 or 0x8160 or 0x8161)
                {
                    reads.Add(access.Address);
                }
            };
            console.RunFrame(program);
            Assert.That(reads, Is.EqualTo(new ushort[] { 0x0361, 0x0360 }));
            Assert.That(console.Peek(0x20), Is.EqualTo(0x69));
            Assert.That(console.Peek(0x21), Is.EqualTo(0x42));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
        }
    }

    [Test]
    public void patched_copy_should_reject_changed_opcodes_stores_branches_and_unobserved_originals()
    {
        // Arrange
        var cases = new[]
        {
            ("A9008521A910852260", "A9A28D40034C4003"),
            ("A9008521A910852260", "A9538D43034C4003"),
            ("A900F002A910852260", "A9008D43034C4003"),
            ("A9008521A910852260", "A9118D4103A9228D41034C4003")
        };
        foreach (var (body, patch) in cases)
        {
            var cartridge = PatchedCopy(body, patch);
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

    private DendyConsole AtCopiedEntry(NromCartridge cartridge, IRecompiledProgram program)
    {
        var console = DendyConsole.PowerOn(cartridge);
        for (var step = 0; step < 100 && console.Cpu.ProgramCounter != 0x0340; step++)
        {
            program.Step(console.Cpu);
        }
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x0340));
        return console;
    }

    private NromCartridge PatchedCopy(string body, string patch, string destination = "A97785234C5480")
    {
        var bytes = new byte[0x60];
        var routine = Convert.FromHexString(body);
        Convert.FromHexString($"A2{routine.Length - 1:X2}BD40809D4003CA10F7{patch}").CopyTo(bytes, 0);
        routine.CopyTo(bytes, 0x40);
        Convert.FromHexString(destination).CopyTo(bytes, 0x50);
        return new InstructionFixture().Cartridge(bytes);
    }
}
