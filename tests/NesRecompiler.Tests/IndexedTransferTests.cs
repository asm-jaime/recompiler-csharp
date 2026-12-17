using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed partial class GameMapTests
{
    private NromCartridge IndexedTransfer(byte[] routine)
    {
        var image = new NromImage(2);
        image.Bytes[16 + 0x7FFD] = 0x80;
        var setup = new List<byte>();
        for (var index = 0; index < routine.Length; index++)
        {
            setup.AddRange([0xA9, routine[index], 0x8D, (byte)(0x40 + index), 0x06]);
        }
        setup.AddRange([0xA2, 3, 0xA0, 2, 0x20, 0x40, 6]);
        setup.AddRange([0x4C, (byte)setup.Count, 0x80]);
        setup.CopyTo(image.Bytes, 16);
        image.Bytes[16 + 0x1101] = 0x21;
        image.Bytes[16 + 0x1202] = 0x83;
        Assert.That(image.Bytes.AsSpan().IndexOf(routine), Is.EqualTo(-1));
        return NromCartridge.FromINes(image.Bytes);
    }

    [Test]
    public void indexed_ram_transfer_should_match_each_written_return_position_separately()
    {
        // Arrange
        var pair = Convert.FromHexString("B9FF909D200360");
        var row = Convert.FromHexString("B9FF909D2003B900929D210360");
        var cartridge = VideoProgram(0x0640, row, pair);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);
        var console = DendyConsole.PowerOn(cartridge);
        var writes = new List<ushort>();
        console.Cpu.BusAccessed += access =>
        {
            if (access is { Kind: BusAccessKind.Write, Address: 0x320 or 0x321 })
            {
                writes.Add(access.Address);
            }
        };
        console.RunFrame(generated);

        // Assert
        Assert.That(writes, Is.EqualTo(new ushort[] { 0x320, 0x321, 0x320 }));
    }

    [Test]
    public void indexed_ram_transfer_should_reject_device_access_and_writes_into_code_mirrors()
    {
        // Arrange
        foreach (var text in new[] { "B900209D200360", "B900929D011F60", "B900929D410D60", "B900929D2003B900929D220360" })
        {
            var cartridge = IndexedTransfer(Convert.FromHexString(text));
            var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
            var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
            var console = AtVideoEntry(cartridge, trace, 0x0640);
            var before = console.Cycles;

            // Act
            var error = Assert.Throws<InvalidOperationException>(() => trace.Step(console.Cpu));

            // Assert
            Assert.That(error!.Message, Does.Contain("outside PRG"));
            Assert.That(console.Cycles, Is.EqualTo(before));
        }
    }

    [Test]
    public void indexed_ram_transfer_should_use_live_indices_and_guard_the_whole_routine()
    {
        // Arrange
        var cartridge = IndexedTransfer(Convert.FromHexString("B9FF909D2003B900929D210360"));
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var trace = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);
        var map = new ExecutionMap(cartridge, game.Instructions);

        // Act
        map.Run(trace, 1, []);
        var files = new ProjectSource().Write(game, cartridge, map);
        var generated = CompileGameSources(files);

        // Assert
        Assert.That(files["ram-code.tsv"], Does.Contain("_Indexed_"));
        foreach (var program in new[] { trace, generated })
        {
            var console = AtVideoEntry(cartridge, program, 0x0640);
            var start = console.Cycles;
            for (var index = 0; index < 5; index++)
            {
                program.Step(console.Cpu);
            }
            Assert.That(console.Cycles - start, Is.EqualTo(25));
            Assert.That(console.Peek(0x323), Is.EqualTo(0x21));
            Assert.That(console.Peek(0x324), Is.EqualTo(0x83));
            Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8048));
            foreach (var offset in new[] { 0, 1, 4, 8, 10, 12 })
            {
                var invalid = AtVideoEntry(cartridge, program, 0x0640);
                program.Step(invalid.Cpu);
                invalid.Write((ushort)(0x0640 + offset), 0);
                var before = invalid.Cycles;
                Assert.That(() => program.Step(invalid.Cpu), Throws.InvalidOperationException);
                Assert.That(invalid.Cycles, Is.EqualTo(before));
            }
        }
    }
}
