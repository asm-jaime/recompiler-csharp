using NesRecompiler.Discovery;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private NromImage RamJumpImage()
    {
        var image = new NromImage();
        Array.Fill(image.Bytes, (byte)2, 16, 16384);
        Convert.FromHexString("A94C8540A9148541A98085428D00204C0F800202E620A91B854140E62140").CopyTo(image.Bytes, 16);
        Convert.FromHexString("400800800080").CopyTo(image.Bytes, 16 + 0x3FFA);
        return image;
    }

    [Test]
    public void ram_jump_should_leave_fact_tracking_on_the_actual_program_writers()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(RamJumpImage().Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var facts = new FactRun(cartridge, new SourceCompiler().Compile(game.Source), null);

        // Act
        facts.Play(4, []);

        // Assert
        Assert.That(facts.Read(4, 0x21), Is.EqualTo(2));
        Assert.That(facts.Writes(0x21, [0x1B]), Is.True);
        Assert.That(facts.Executed([0x0840]), Is.False);
    }

    [Test]
    public void ram_jump_should_reach_the_debug_watch_and_coverage_report()
    {
        // Arrange
        var image = RamJumpImage();
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var program = new SourceCompiler().Compile(game.Source);
        var folder = Directory.CreateTempSubdirectory();
        var input = Path.Combine(folder.FullName, "input.nes");
        var report = Path.Combine(folder.FullName, "coverage.tsv");
        try
        {
            File.WriteAllBytes(input, image.Bytes);

            // Act
            var status = new GameHost().Run([input, "--record", folder.FullName, "4", "--original",
                "--watch-write", "0021", "--coverage", report], program, cartridge.ImageSha256);

            // Assert
            Assert.That(status, Is.Zero);
            Assert.That(File.ReadAllText(report), Does.Contain("801B\t0001B\tRAM_0840\tRAM jump\t2"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void ram_jump_should_reject_an_overwritten_opcode_or_target_outside_prg()
    {
        // Arrange
        foreach (var (opcode, high) in new[] { (0xEA, 0x80), (0x4C, 0x60) })
        {
            var image = RamJumpImage();
            image.Bytes[17] = (byte)opcode;
            image.Bytes[25] = (byte)high;
            var cartridge = NromCartridge.FromINes(image.Bytes);
            var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
            var program = new SourceCompiler().Compile(game.Source);
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);
            console.Write(0x2000, 0x80);

            // Act
            var failure = Assert.Throws<InvalidOperationException>(() => console.RunFrame(program));

            // Assert
            Assert.That(failure!.Message, Does.Contain("outside PRG at CPU $0840"));
        }
    }

    [Test]
    public void nmi_through_a_ram_jump_should_fetch_the_modified_destination_and_report_both_mapped_targets()
    {
        // Arrange
        var image = RamJumpImage();
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, compilation.Instructions);
        var pages = new SourceCompiler().Compile(compilation.Source);
        var map = new ExecutionMap(cartridge, compilation.Instructions);

        // Act
        map.Run(trace, 4, []);
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        foreach (var program in new[] { trace, pages, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var reads = new List<(long Cycle, ushort Address, byte Value)>();
            var visits = new List<RuleVisit>();
            console.Cpu.RuleCompleted += visits.Add;
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address is >= 0x0840 and <= 0x0842)
                {
                    reads.Add((access.Cycle, access.Address, access.Value));
                }
            };
            for (var frame = 0; frame < 4; frame++)
            {
                console.RunFrame(program);
            }
            Assert.That(console.Peek(0x20), Is.EqualTo(1));
            Assert.That(console.Peek(0x21), Is.EqualTo(2));
            Assert.That(reads.Select(read => read.Value), Is.EqualTo(new byte[]
                { 0x4C, 0x14, 0x80, 0x4C, 0x1B, 0x80, 0x4C, 0x1B, 0x80 }));
            foreach (var fetch in reads.Chunk(3))
            {
                Assert.That(fetch.Select(read => read.Address), Is.EqualTo(new[] { 0x0840, 0x0841, 0x0842 }));
                Assert.That(fetch[^1].Cycle - fetch[0].Cycle, Is.EqualTo(2));
            }
            Assert.That(visits.Where(visit => visit.Execution == "RAM jump").Select(visit => visit.Offset),
                Is.EqualTo(new[] { 0x14, 0x1B, 0x1B }));
        }
        Assert.That(files["ram-jumps.tsv"], Does.Contain("0840\t8014\t00014\t1").And.Contain("0840\t801B\t0001B\t2"));
    }

    private NromImage IndirectJumpImage(byte pointerPage)
    {
        var image = RamJumpImage();
        Convert.FromHexString("A96C8540A9FF8541A9028542A9208DFF02A9808D00028D00204C1980").CopyTo(image.Bytes, 16);
        image.Bytes[16 + 9] = pointerPage;
        Convert.FromHexString("E620A9288DFF0240E62140").CopyTo(image.Bytes, 16 + 0x20);
        image.Bytes[16 + 0x2FF] = 0x28;
        image.Bytes[16 + 0x200] = 0x80;
        return image;
    }

    [Test]
    public void indirect_ram_jump_should_fetch_both_pointer_bytes_with_page_wrap_and_follow_changes()
    {
        // Arrange
        var cartridge = NromCartridge.FromINes(IndirectJumpImage(2).Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, compilation.Instructions);
        var map = new ExecutionMap(cartridge, compilation.Instructions);

        // Act
        map.Run(trace, 4, []);
        var files = new ProjectSource().Write(compilation, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-jumps.tsv"], Does.Contain("0840\t8020\t00020\t1").And.Contain("0840\t8028\t00028\t2"));
        foreach (var program in new[] { trace, generated })
        {
            var console = DendyConsole.PowerOn(cartridge);
            var reads = new List<BusAccess>();
            var visits = new List<RuleVisit>();
            console.Cpu.RuleCompleted += visits.Add;
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address is 0x0840 or 0x0841 or 0x0842 or 0x02FF or 0x0200 && access.Kind == BusAccessKind.Read)
                {
                    reads.Add(access);
                }
            };
            for (var frame = 0; frame < 4; frame++)
            {
                console.RunFrame(program);
            }
            Assert.That(console.Peek(0x20), Is.EqualTo(1));
            Assert.That(console.Peek(0x21), Is.EqualTo(2));
            Assert.That(reads, Has.Count.EqualTo(15));
            foreach (var fetch in reads.Chunk(5))
            {
                Assert.That(fetch.Select(read => read.Address), Is.EqualTo(new[] { 0x0840, 0x0841, 0x0842, 0x02FF, 0x0200 }));
                Assert.That(fetch[^1].Cycle - fetch[0].Cycle, Is.EqualTo(4));
            }
            Assert.That(visits.Where(visit => visit.Execution == "RAM indirect jump").Select(visit => visit.Offset),
                Is.EqualTo(new[] { 0x20, 0x28, 0x28 }));
        }
    }

    [Test]
    public void indirect_ram_jump_should_accept_mapped_prg_pointers_and_reject_io_and_unmapped_targets()
    {
        // Arrange
        foreach (var page in new byte[] { 0x82, 0x20, 0x40, 0x60, 0x03 })
        {
            var cartridge = NromCartridge.FromINes(IndirectJumpImage(page).Bytes);
            var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
            var program = new SourceCompiler().Compile(game.Source);
            var console = DendyConsole.PowerOn(cartridge);
            console.RunFrame(program);

            // Act
            if (page == 0x82)
            {
                console.RunFrame(program);
            }

            // Assert
            if (page == 0x82)
            {
                Assert.That(console.Peek(0x21), Is.EqualTo(1));
            }
            else
            {
                var failure = Assert.Throws<InvalidOperationException>(() => console.RunFrame(program));
                Assert.That(failure!.Message, Does.Contain("outside PRG at CPU $0840"));
            }
        }
    }
}
