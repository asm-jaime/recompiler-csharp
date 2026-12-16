using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CompatibilityTests
{
    [Test]
    public void compatibility_should_record_the_first_unmapped_write_even_if_execution_continues()
    {
        // Arrange
        var image = new NromImage();
        new byte[] { 0xA9, 0x37, 0x8D, 8, 0x50, 0x8D, 0, 0xA0, 0x4C, 8, 0x80 }.CopyTo(image.Bytes, 16);
        image.Bytes[0x400D] = 0x80;
        var probe = new CompatibilityProbe(1, 1);

        // Act
        var result = probe.Check(image.Bytes, cartridge =>
            new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source));

        // Assert
        Assert.That(result.FirstUnmappedWrite, Is.EqualTo(new BusAccess(13, BusAccessKind.Write, 0x5008, 0x37)));
        Assert.That(result.Frames, Is.EqualTo(2));
        Assert.That(result.Gameplay, Is.EqualTo("unconfirmed"));
    }

    [Test]
    public void compatibility_report_should_separate_loader_rejection_from_failed_compilation()
    {
        // Arrange
        var probe = new CompatibilityProbe(2, 3);
        var image = new NromImage();

        // Act
        var rejected = probe.Check([], _ => throw new InvalidOperationException());
        var compilation = probe.Check(image.Bytes, _ => throw new InvalidDataException("compiler failed"));

        // Assert
        Assert.That(rejected.Load, Is.EqualTo("failed"));
        Assert.That(rejected.Compile, Is.EqualTo("skipped"));
        Assert.That(compilation.Load, Is.EqualTo("passed"));
        Assert.That(compilation.Compile, Is.EqualTo("failed"));
        Assert.That(compilation.Boot, Is.EqualTo("skipped"));
        Assert.That(compilation.Error, Is.EqualTo("compiler failed"));
    }

    [Test]
    public void compatibility_report_should_keep_blank_execution_and_unresponsive_gameplay_unconfirmed()
    {
        // Arrange
        var image = new NromImage();
        new byte[] { 0x4C, 0, 0x80 }.CopyTo(image.Bytes, 16);
        image.Bytes[0x400D] = 0x80;
        var probe = new CompatibilityProbe(3, 4);

        // Act
        var result = probe.Check(image.Bytes, cartridge =>
            new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source));

        // Assert
        Assert.That(result.Compile, Is.EqualTo("passed"));
        Assert.That(result.Boot, Is.EqualTo("blank"));
        Assert.That(result.Gameplay, Is.EqualTo("unconfirmed"));
        Assert.That(result.Frames, Is.EqualTo(7));
    }

    [Test]
    public void trace_compiler_should_match_emitted_pages_through_a_mapped_operand_and_unofficial_instruction()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        new byte[] { 0xA9, 7, 0x8D, 0, 0x80, 0xA9, 1, 0x8D, 1, 0x80, 0x4C, 0xFF, 0x9F }
            .CopyTo(image.Bytes, 16 + 24576);
        image.Bytes[16 + 8191] = 0xAB;
        new byte[] { 42, 0x87, 3, 0x4C, 3, 0xA0 }.CopyTo(image.Bytes, 16 + 8192);
        image.Bytes[16 + 32764] = 0;
        image.Bytes[16 + 32765] = 0xE0;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var compilation = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var original = DendyConsole.PowerOn(cartridge);
        var trace = DendyConsole.PowerOn(cartridge);
        var expected = new List<BusAccess>();
        var actual = new List<BusAccess>();
        original.Cpu.BusAccessed += expected.Add;
        trace.Cpu.BusAccessed += actual.Add;

        // Act
        original.RunFrame(new SourceCompiler().Compile(compilation.Source));
        trace.RunFrame(new Cli.TraceCompiler().Compile(cartridge, compilation.Instructions));

        // Assert
        Assert.That(trace.Peek(3), Is.EqualTo(42));
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(trace.Cpu.State, Is.EqualTo(original.Cpu.State));
    }

    [Test]
    public void summary_should_count_blank_boot_and_late_failure_separately_from_input_response()
    {
        // Arrange
        var summary = new CompatibilitySummary();
        var late = new CompatibilityResult { Load = "passed", Compile = "passed", Boot = "picture", Gameplay = "failed" };
        var blank = new CompatibilityResult { Load = "passed", Compile = "passed", Boot = "blank", Gameplay = "unconfirmed" };
        var response = new CompatibilityResult { Load = "passed", Compile = "passed", Boot = "picture", Gameplay = "input-response" };

        // Act
        summary.Add(4, late);
        summary.Add(4, blank);
        summary.Add(4, response);
        summary.Add(1, new CompatibilityResult { Load = "failed" });

        // Assert
        Assert.That(summary.Table(), Does.Contain("| 4 | 3 | 3 | 3 | 3 | 2 | 2 | 1 |"));
        Assert.That(summary.Table(), Does.Contain("| Total | 4 | 3 | 3 | 3 | 2 | 2 | 1 |"));
    }

    [Test]
    public void cli_trace_should_identify_a_jam_opcode_when_no_candidate_exists()
    {
        // Arrange
        var image = new NromImage();
        Array.Fill(image.Bytes, (byte)2, 16, 16384);
        image.Bytes[16] = 0x92;
        image.Bytes[0x400C] = 0;
        image.Bytes[0x400D] = 0x80;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var game = new NesPipeline().CompileGame(cartridge, forTrace: true);
        var map = new Discovery.ExecutionMap(cartridge, game.Instructions);
        var program = new Cli.TraceCompiler().Compile(cartridge, game.Instructions);

        // Act
        Action trace = () => map.Run(program, 1, []);

        // Assert
        Assert.That(trace, Throws.TypeOf<InvalidOperationException>()
            .With.Message.Contains("JAM").And.Message.Contains("$92").And.Message.Contains("frame 1"));
    }
}
