using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    [Test]
    public void cartridge_video_copy_should_read_internal_ram_and_its_mirrors_without_relaxing_the_guard()
    {
        // Arrange
        var routine = Convert.FromHexString("A5118D0620A5128D0620AD12008D0720AD11188D072060");

        // Act
        var cartridge = VideoProgram(0x6100, routine);

        // Assert
        CheckFixedTransfer(cartridge, 0x6100, routine, 9, 36, [0x20, 0x44, 0x44, 0x20]);
    }

    [Test]
    public void internal_video_transfer_should_use_the_callers_address_and_three_live_register_values()
    {
        // Arrange
        var routine = Convert.FromHexString("A0018D06208E0620A902A2038C07208D07208E072060");
        var cartridge = VideoProgram(0x0340, routine);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-video.tsv"], Does.Contain("0340\t0341\t2007").And.Contain("0348\t0349\t2007")
            .And.Contain("034A\t034B\t2007"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtVideoEntry(cartridge, program, 0x0340);
            console.Write(0x0341, 0x14);
            console.Write(0x0349, 0x24);
            console.Write(0x034B, 0x34);
            var writes = new List<BusAccess>();
            var start = console.Cycles;
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Write)
                {
                    writes.Add(access with { Cycle = console.Cycles - start });
                }
            };
            for (var index = 0; index < 9; index++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(writes, Is.EqualTo(new[]
            {
                new BusAccess(6, BusAccessKind.Write, 0x2006, 0x53),
                new BusAccess(10, BusAccessKind.Write, 0x2006, 0),
                new BusAccess(18, BusAccessKind.Write, 0x2007, 0x14),
                new BusAccess(22, BusAccessKind.Write, 0x2007, 0x24),
                new BusAccess(26, BusAccessKind.Write, 0x2007, 0x34)
            }));
            Assert.That(console.Cycles - start, Is.EqualTo(32));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8073));
            foreach (var address in new ushort[] { 0x0343, 0x0348, 0x034D, 0x0355 })
            {
                var invalid = AtVideoEntry(cartridge, program, 0x0340);
                program.Step(invalid.Cpu);
                invalid.Write(address, 0xFF);
                var before = invalid.Cycles;
                Assert.That(() => program.Step(invalid.Cpu), Throws.InvalidOperationException);
                Assert.That(invalid.Cycles, Is.EqualTo(before));
            }
        }
    }

    [Test]
    public void internal_video_fill_should_repeat_the_callers_accumulator_and_guard_the_return()
    {
        // Arrange
        var routine = Convert.FromHexString("8D07208D07208D072060");

        // Act
        var cartridge = VideoProgram(0x0340, routine);

        // Assert
        CheckFixedTransfer(cartridge, 0x0340, routine, 4, 18, [0x53, 0x53, 0x53]);
    }

    [Test]
    public void cartridge_video_fill_should_keep_register_loads_and_stores_in_bus_order()
    {
        // Arrange
        var routine = Convert.FromHexString("A9208D0620A9408D0620A203A0058E07208D07208C072060");

        // Act
        var cartridge = VideoProgram(0x6100, routine);

        // Assert
        CheckFixedTransfer(cartridge, 0x6100, routine, 10, 34, [0x20, 0x40, 3, 0x40, 5]);
    }

    [Test]
    public void cartridge_video_copy_should_read_live_zero_page_and_cartridge_data_with_fixed_addresses()
    {
        // Arrange
        var routine = Convert.FromHexString("A5118D0620A5128D0620AD40608D0720AD41608D072060");

        // Act
        var cartridge = VideoProgram(0x6100, routine);

        // Assert
        CheckFixedTransfer(cartridge, 0x6100, routine, 9, 36, [0x20, 0x44, 0x56, 0x78]);
    }

    [Test]
    public void cartridge_video_copy_should_guard_multiple_buffered_rows_through_the_final_return()
    {
        // Arrange
        var routine = Convert.FromHexString("A9208D0620A9448D0620AD40608D0720AD41608D0720" +
            "A9208D0620A9648D0620AD41608D0720AD40608D072060");

        // Act
        var cartridge = VideoProgram(0x6100, routine);

        // Assert
        CheckFixedTransfer(cartridge, 0x6100, routine, 17, 62, [0x20, 0x44, 0x56, 0x78, 0x20, 0x64, 0x78, 0x56]);
    }

    [Test]
    public void cartridge_video_fill_should_distinguish_rebuilt_sequences_at_the_same_entry()
    {
        // Arrange
        var first = Convert.FromHexString("A9208D0620A9408D0620A2038E07208D072060");
        var second = Convert.FromHexString("A9218D0620A9428D0620A0058C07208C07208D072060");
        var cartridge = VideoProgram(0x6100, first, second);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);
        var console = AtVideoEntry(cartridge, generated, 0x6100);
        var writes = new List<byte>();
        console.Cpu.BusAccessed += access =>
        {
            if (access.Kind == BusAccessKind.Write && access.Address == 0x2007)
            {
                writes.Add(access.Value);
            }
        };
        console.RunFrame(generated);

        // Assert
        Assert.That(writes, Is.EqualTo(new byte[] { 3, 0x40, 5, 5, 0x42 }));
        var variants = files["ram-code.tsv"].Split(Environment.NewLine)
            .Where(row => row.StartsWith("6100\t")).Select(row => row.Split('\t')[^1]);
        Assert.That(variants.Distinct().Count(), Is.EqualTo(2));
        var invalid = AtVideoEntry(cartridge, generated, 0x6100);
        invalid.Write(0x6101, 0x21);
        Assert.That(() => generated.Step(invalid.Cpu), Throws.InvalidOperationException);
    }

    private NromCartridge VideoProgram(ushort address, params byte[][] routines)
    {
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        image.Bytes[16 + 0x7FFD] = 0x80;
        var setup = new List<byte>();
        foreach (var routine in routines)
        {
            for (var index = 0; index < routine.Length; index++)
            {
                var destination = address + index;
                setup.AddRange([0xA9, routine[index], 0x8D, (byte)destination, (byte)(destination >> 8)]);
            }
            setup.AddRange([0xA9, 0x53, 0x20, (byte)address, (byte)(address >> 8)]);
        }
        setup.AddRange([0x4C, (byte)setup.Count, 0x80]);
        setup.CopyTo(image.Bytes, 16);
        foreach (var routine in routines)
        {
            Assert.That(image.Bytes.AsSpan().IndexOf(routine), Is.EqualTo(-1));
        }
        return NromCartridge.FromINes(image.Bytes);
    }

    private void CheckFixedTransfer(NromCartridge cartridge, ushort address, byte[] routine,
        int steps, int cycles, byte[] expected)
    {
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        Assert.That(files["ram-code.tsv"], Does.Contain("_Video_Fixed"));
        var generated = CompileGameSources(files);
        foreach (var program in new[] { trace, generated })
        {
            var console = AtVideoEntry(cartridge, program, address);
            console.Write(0x11, 0x20);
            console.Write(0x12, 0x44);
            console.Write(0x6040, 0x56);
            console.Write(0x6041, 0x78);
            var start = console.Cycles;
            var visits = new List<RuleVisit>();
            var writes = new List<byte>();
            console.Cpu.RuleCompleted += visits.Add;
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Write)
                {
                    writes.Add(access.Value);
                }
            };
            for (var index = 0; index < steps; index++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cycles - start, Is.EqualTo(cycles));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8005 + 5 * routine.Length));
            Assert.That(writes, Is.EqualTo(expected));
            Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("RAM video transfer", steps)));
            foreach (var index in new[] { 1, routine.Length - 3, routine.Length - 1 })
            {
                var invalid = AtVideoEntry(cartridge, program, address);
                program.Step(invalid.Cpu);
                invalid.Write((ushort)(address + index), 0xFF);
                var before = invalid.Cycles;
                Assert.That(() => program.Step(invalid.Cpu), Throws.InvalidOperationException);
                Assert.That(invalid.Cycles, Is.EqualTo(before));
            }
        }
    }

    [Test]
    public void video_transfer_should_keep_each_observed_jump_fixed_across_live_data_changes()
    {
        // Arrange
        var bytes = new byte[0x100];
        Convert.FromHexString("A20CBD40809D4003CA10F7A9558D4103A9508D4B03A9808D4C034C4003").CopyTo(bytes, 0);
        Convert.FromHexString("A9108D0720A9208D07204C4D03").CopyTo(bytes, 0x40);
        Convert.FromHexString("E624A524C902F008A9668D41034C4003A9708D4B034C4003").CopyTo(bytes, 0x50);
        Convert.FromHexString("E6254C7280").CopyTo(bytes, 0x70);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        var console = AtVideoEntry(cartridge, generated, 0x0340);
        console.Write(0x341, 0x88);
        var writes = new List<byte>();
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Kind: BusAccessKind.Write, Address: 0x2007 })
            {
                writes.Add(access.Value);
            }
        };
        console.RunFrame(generated);
        Assert.That(writes, Is.EqualTo(new byte[] { 0x88, 0x20, 0x66, 0x20, 0x66, 0x20 }));
        Assert.That(console.Peek(0x24), Is.EqualTo(2));
        Assert.That(console.Peek(0x25), Is.EqualTo(1));
        Assert.That(files["ram-video.tsv"].Split(Environment.NewLine), Has.Length.EqualTo(5));
        var invalid = AtVideoEntry(cartridge, generated, 0x0340);
        invalid.Write(0x34B, 0x69);
        var cycles = invalid.Cycles;
        Assert.That(() => generated.Step(invalid.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
        Assert.That(invalid.Cycles, Is.EqualTo(cycles));
    }

    [Test]
    public void cartridge_video_transfer_should_map_unbacked_code_and_supplemental_visits_by_variant()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        image.Bytes[16 + 0x7FFD] = 0x80;
        var setup = new List<byte>();
        var routine = Convert.FromHexString("A9048D0720A90B8D072060");
        for (var index = 0; index < routine.Length; index++)
        {
            setup.AddRange([0xA9, routine[index], 0x8D, (byte)index, 0x60]);
        }
        setup.AddRange(Convert.FromHexString("2000604C3A80"));
        setup.CopyTo(image.Bytes, 16);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        map.RunRamTrace(trace, 1, new Dictionary<int, byte> { [1] = 1 });
        var files = new ProjectSource().Write(game, cartridge, map);

        // Assert
        Assert.That(image.Bytes.AsSpan().IndexOf(routine), Is.EqualTo(-1));
        Assert.That(files["ram-code.tsv"], Does.Contain("6000\t00000\tLoadAccumulatorImmediate\t6000\t1\tWRAM")
            .And.Contain("\t_Video"));
        Assert.That(files["ram-traces.tsv"], Does.Contain("1\t6000\tWRAM\t00000\t1\t6000\t_Video"));
        Assert.That(files.ContainsKey("ram-patches.tsv"), Is.False);
        var source = files["Recompiled/Ram.cs"].Split(Environment.NewLine);
        foreach (var row in files["ram-video.tsv"].Split(Environment.NewLine).Skip(1))
        {
            var fields = row.Split('\t');
            var line = int.Parse(fields[^1].Split(':')[1]);
            Assert.That(source[line - 1], Does.Contain($"machine.LoadAccumulatorImmediate(machine.VideoBytesFrom(0x{fields[0]})[1])"));
        }
    }

    [Test]
    public void cartridge_video_transfer_should_compile_live_bytes_and_recheck_the_entire_sequence()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        image.Bytes[16 + 0x7FFD] = 0x80;
        Convert.FromHexString("A20ABD40809DF57FCA10F720F57F4C0E80").CopyTo(image.Bytes, 16);
        Convert.FromHexString("A90F8D0720A9228D072060").CopyTo(image.Bytes, 16 + 0x40);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-video.tsv"], Does.Contain("7FF5\t7FF6\t2007").And.Contain("7FFA\t7FFB\t2007"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtVideoEntry(cartridge, program, 0x7FF5);
            console.Write(0x7FF6, 0x53);
            var bus = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            var start = console.Cycles;
            console.Cpu.BusAccessed += access => bus.Add(access with { Cycle = console.Cycles - start });
            console.Cpu.RuleCompleted += visits.Add;
            for (var index = 0; index < 5; index++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x800E));
            Assert.That(console.Cpu.State.StackPointer, Is.EqualTo(0xFD));
            Assert.That(console.Cycles - start, Is.EqualTo(18));
            Assert.That(bus.Where(access => access.Kind == BusAccessKind.Write), Is.EqualTo(new[]
            {
                new BusAccess(6, BusAccessKind.Write, 0x2007, 0x53),
                new BusAccess(12, BusAccessKind.Write, 0x2007, 0x22)
            }));
            Assert.That(bus.Take(11).Where(access => access.Kind == BusAccessKind.Read)
                .Select(access => (int)access.Address), Is.EqualTo(Enumerable.Range(0x7FF5, 10)));
            Assert.That(visits.Select(visit => visit.Execution), Is.EqualTo(Enumerable.Repeat("RAM video transfer", 5)));
            foreach (var address in new ushort[] { 0x7FF5, 0x7FF8, 0x7FFC, 0x7FFE, 0x7FFF, 0xA001 })
            {
                var invalid = AtVideoEntry(cartridge, program, 0x7FF5);
                program.Step(invalid.Cpu);
                invalid.Write(address, 0);
                var cycles = invalid.Cycles;
                Assert.That(() => program.Step(invalid.Cpu), Throws.InvalidOperationException.With.Message.Contains("$7FF7"));
                Assert.That(invalid.Cycles, Is.EqualTo(cycles));
            }
        }
    }

    [Test]
    public void copied_video_transfer_should_allow_unseen_address_and_data_but_pin_control_stores_and_exit()
    {
        // Arrange
        var bytes = new byte[0x80];
        Convert.FromHexString("A219BD40809D4003CA10F7A9118D50032040034C1380").CopyTo(bytes, 0);
        Convert.FromHexString("A9048D0020A9208D0620A9408D0620A9108D0720A9128D072060").CopyTo(bytes, 0x40);
        var cartridge = new InstructionFixture().Cartridge(bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-video.tsv"], Does.Contain("034A\t034B\t2006").And.Contain("034F\t0350\t2007"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtVideoEntry(cartridge, program, 0x0340);
            console.Write(0x34B, 0x80);
            console.Write(0x350, 0x54);
            var writes = new List<byte>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Kind == BusAccessKind.Write)
                {
                    writes.Add(access.Value);
                }
            };
            for (var index = 0; index < 11; index++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(writes, Is.EqualTo(new byte[] { 4, 0x20, 0x80, 0x54, 0x12 }));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8013));
        }
        foreach (var address in new ushort[] { 0x341, 0x34F, 0x352, 0x359 })
        {
            var invalid = AtVideoEntry(cartridge, generated, 0x0340);
            invalid.Write(address, 0xFE);
            var cycles = invalid.Cycles;
            Assert.That(() => generated.Step(invalid.Cpu), Throws.InvalidOperationException.With.Message.Contains("$0340"));
            Assert.That(invalid.Cycles, Is.EqualTo(cycles));
        }
    }

    private DendyConsole AtVideoEntry(NromCartridge cartridge, IRecompiledProgram program, ushort address)
    {
        var console = DendyConsole.PowerOn(cartridge);
        for (var step = 0; step < 150 && console.Cpu.ProgramCounter != address; step++)
        {
            program.Step(console.Cpu);
        }
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(address));
        return console;
    }
}
