using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class LoadTests
{
    private readonly InstructionFixture fixture = new();

    [Test]
    public void generated_ldx_immediate_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xA2);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 2);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_ldx_immediate_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xA2);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void generated_lda_absolute_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xAD);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 3);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_lda_absolute_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xAD);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void ldx_and_lda_from_mirrored_prg_should_match_the_dendy_trace()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xA2, 0x80, 0xAD, 0x0A, 0xC0, 0x85, 0x02, 0x4C, 0x07, 0x80, 0x35]);
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<string>();
        const int resetCycles = 7;
        machine.BusAccessed += access =>
            trace.Add($"{resetCycles + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-ldx-lda.txt");

        // Act
        program.Step(machine);
        var afterLdx = machine.State;
        program.Step(machine);
        program.Step(machine);

        // Assert
        Assert.That(afterLdx, Is.EqualTo(new CpuState(0x8002, 0xFD, 0, 0x80, 0, 0xA4)));
        Assert.That(machine.State, Is.EqualTo(new CpuState(0x8007, 0xFD, 0x35, 0x80, 0, 0x24)));
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0x35));
        Assert.That(trace, Is.EqualTo(File.ReadAllLines(path)));
        Assert.That(compilation.Instructions[1].HighOffset, Is.EqualTo(4));
    }

    [Test]
    public void lda_absolute_should_read_live_mirrored_ram_on_the_fourth_cycle()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xA9, 0x81, 0x85, 0x34, 0xA9, 0, 0xAD, 0x34, 0x18, 0x4C, 0x00, 0x80]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);
        program.Step(machine);
        program.Step(machine);
        program.Step(machine);
        var before = machine.State;
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        program.Step(machine);

        // Assert
        Assert.That(before.Status, Is.EqualTo(0x26));
        Assert.That(machine.State, Is.EqualTo(before with { Accumulator = 0x81, ProgramCounter = 0x8009, Status = 0xA4 }));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(8, BusAccessKind.Read, 0x8006, 0xAD),
            new BusAccess(9, BusAccessKind.Read, 0x8007, 0x34),
            new BusAccess(10, BusAccessKind.Read, 0x8008, 0x18),
            new BusAccess(11, BusAccessKind.Read, 0x1834, 0x81)
        }));
    }

    [Test]
    public void lda_absolute_should_refuse_unimplemented_status_reads()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xAD, 0x02, 0x20, 0x4C, 0x00, 0x80]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);

        // Act
        Action run = () => program.Step(machine);

        // Assert
        Assert.That(run, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$2002"));
    }

    [Test]
    public void loads_should_preserve_the_other_register_and_replace_zero_with_negative()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xA2, 0x00, 0xAD, 0x34, 0x12, 0x4C, 0, 0x80]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bus.Memory[0x8000] = 0xA2;
        bus.Memory[0x8002] = 0xAD;
        bus.Memory[0x8003] = 0x34;
        bus.Memory[0x8004] = 0x12;
        bus.Memory[0x1234] = 0x80;
        var machine = new RecompiledMachine(bus, new CpuState(0x8000, 0xFD, 0x5A, 1, 2, 0x20));

        // Act
        program.Step(machine);
        var afterLdx = machine.State;
        program.Step(machine);

        // Assert
        Assert.That(afterLdx, Is.EqualTo(new CpuState(0x8002, 0xFD, 0x5A, 0, 2, 0x22)));
        Assert.That(machine.State, Is.EqualTo(new CpuState(0x8005, 0xFD, 0x80, 0, 2, 0xA0)));
    }

    [Test]
    public void ldx_immediate_at_the_end_of_the_flat_bus_should_fetch_the_operand_at_zero()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFF] = 0xA2;
        bus.Memory[0] = 0x81;
        var machine = new RecompiledMachine(bus, new CpuState(0xFFFF, 0xFD, 0, 0, 0, 0x22));
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.LoadXImmediate(0x81);

        // Assert
        Assert.That(machine.State, Is.EqualTo(new CpuState(1, 0xFD, 0, 0x81, 0, 0xA0)));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0xFFFF, 0xA2),
            new BusAccess(2, BusAccessKind.Read, 0, 0x81)
        }));
    }

    [Test]
    public void lda_absolute_should_fetch_the_high_byte_at_zero_then_read_the_target()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFE] = 0xAD;
        bus.Memory[0xFFFF] = 0x34;
        bus.Memory[0] = 0x12;
        bus.Memory[0x1234] = 0x42;
        var machine = new RecompiledMachine(bus, new CpuState(0xFFFE, 0xFD, 0, 0, 0, 0x20));
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.LoadAccumulatorAbsolute(0x1234);

        // Assert
        Assert.That(machine.State, Is.EqualTo(new CpuState(1, 0xFD, 0x42, 0, 0, 0x20)));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0xFFFE, 0xAD),
            new BusAccess(2, BusAccessKind.Read, 0xFFFF, 0x34),
            new BusAccess(3, BusAccessKind.Read, 0, 0x12),
            new BusAccess(4, BusAccessKind.Read, 0x1234, 0x42)
        }));
    }

    [Test]
    public void ldx_immediate_should_poll_irq_on_the_opcode_fetch()
    {
        // Arrange
        byte[] instruction = [0xA2, 0x00];

        // Act
        var early = fixture.RunWithIrq(instruction, 1);
        var late = fixture.RunWithIrq(instruction, 2);

        // Assert
        Assert.That(early[6], Is.EqualTo(new BusAccess(7, BusAccessKind.Write, 0x01FB, 0x2A)));
        Assert.That(early[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(late[^1].Address, Is.EqualTo(0x8004));
    }

    [Test]
    public void lda_absolute_should_poll_irq_before_the_data_read()
    {
        // Arrange
        byte[] instruction = [0xAD, 0x00, 0x80];

        // Act
        var early = fixture.RunWithIrq(instruction, 3);
        var late = fixture.RunWithIrq(instruction, 4);

        // Assert
        Assert.That(early[3], Is.EqualTo(new BusAccess(4, BusAccessKind.Read, 0x8000, 0xAD)));
        Assert.That(early[8], Is.EqualTo(new BusAccess(9, BusAccessKind.Write, 0x01FB, 0xA8)));
        Assert.That(late[^1].Address, Is.EqualTo(0x8005));
    }
}
