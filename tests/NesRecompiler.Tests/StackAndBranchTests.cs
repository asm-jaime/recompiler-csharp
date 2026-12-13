using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class StackAndBranchTests
{
    private readonly InstructionFixture fixture = new();

    [Test]
    public void generated_txs_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x9A);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 1);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_txs_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x9A);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void generated_bpl_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x10);

        // Act
        var count = vectors.CheckGeneratedRelative();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_bpl_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x10);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void txs_and_all_three_bpl_timings_should_match_the_dendy_trace()
    {
        // Arrange
        byte[] bytes = [0xA2, 0x80, 0x9A, 0x10, 0x02, 0xA9, 0, 0x10, 4, 0x4C, 0xFC, 0x80, 0,
            0xA9, 0x35, 0x85, 2, 0x10, 0xFE, 0x4C, 6, 0x81];
        var cartridge = fixture.Cartridge(bytes, 0x80F5);
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<string>();
        const int resetCycles = 7;
        machine.BusAccessed += access =>
            trace.Add($"{resetCycles + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-txs-bpl.txt");

        // Act
        for (var step = 0; step < 8; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(trace, Is.EqualTo(File.ReadAllLines(path)));
        Assert.That(machine.State, Is.EqualTo(new CpuState(0x8106, 0x80, 0x35, 0x80, 0, 0x24)));
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0x35));
        Assert.That(compilation.Instructions.Select(instruction => instruction.Address), Is.EquivalentTo(
            new[] { 0x80F5, 0x80F7, 0x80F8, 0x80FA, 0x80FC, 0x80FE, 0x8102, 0x8104, 0x8106, 0x8108 }));
    }

    [Test]
    public void bpl_should_follow_a_negative_offset_across_a_page_and_exit_on_negative()
    {
        // Arrange
        byte[] bytes = [0x4C, 0x00, 0x81, 0xA2, 0x80, 0x10, 0xFC, 0x4C, 0x02, 0x81];
        var cartridge = fixture.Cartridge(bytes, 0x80FB);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);
        program.Step(machine);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        program.Step(machine);
        var taken = machine.ProgramCounter;
        program.Step(machine);
        program.Step(machine);

        // Assert
        Assert.That(taken, Is.EqualTo(0x80FE));
        Assert.That(trace[2], Is.EqualTo(new BusAccess(6, BusAccessKind.Read, 0x8102, 0x4C)));
        Assert.That(trace[3], Is.EqualTo(new BusAccess(7, BusAccessKind.Read, 0x81FE, 0)));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8102));
        Assert.That(machine.Cycles, Is.EqualTo(11));
    }

    [Test]
    public void discovery_should_reject_an_unsupported_branch_target_after_a_fallthrough_loop()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x10, 3, 0x4C, 2, 0x80, 0x02]);

        // Act
        Action compile = () => new NesPipeline().Compile(cartridge);

        // Assert
        Assert.That(compile, Throws.TypeOf<NotSupportedException>()
            .With.Message.Contains("$02").And.Message.Contains("$8005"));
    }

    [Test]
    public void txs_at_the_end_of_the_flat_bus_should_read_zero_and_preserve_flags()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFF] = 0x9A;
        bus.Memory[0] = 0x10;
        var initial = new CpuState(0xFFFF, 0xFD, 1, 0xFF, 2, 0x22);
        var machine = new RecompiledMachine(bus, initial);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.TransferXToStackPointer();

        // Assert
        Assert.That(machine.State, Is.EqualTo(initial with { ProgramCounter = 0, StackPointer = 0xFF }));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0xFFFF, 0x9A),
            new BusAccess(2, BusAccessKind.Read, 0, 0x10)
        }));
    }

    [Test]
    public void bpl_at_the_end_of_the_flat_bus_should_wrap_both_operand_and_target()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFF] = 0x10;
        bus.Memory[0] = 0xFE;
        bus.Memory[1] = 0x42;
        bus.Memory[0xFF] = 0x35;
        var initial = new CpuState(0xFFFF, 0xFD, 1, 2, 3, 0x22);
        var machine = new RecompiledMachine(bus, initial);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.BranchIfPositive(0xFE);

        // Assert
        Assert.That(machine.State, Is.EqualTo(initial));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0xFFFF, 0x10),
            new BusAccess(2, BusAccessKind.Read, 0, 0xFE),
            new BusAccess(3, BusAccessKind.Read, 1, 0x42),
            new BusAccess(4, BusAccessKind.Read, 0xFF, 0x35)
        }));
    }

    [Test]
    public void bpl_crossing_a_page_should_keep_an_irq_latched_on_the_opcode_fetch()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0x80FD] = 0x10;
        bus.Memory[0x80FE] = 3;
        var machine = new RecompiledMachine(bus, new CpuState(0x80FD, 0xFD, 0, 0, 0, 0x20));
        machine.BusAccessed += access => bus.IrqAsserted = access.Cycle == 1;

        // Act
        machine.BranchIfPositive(3);
        var entered = machine.TryEnterIrq();

        // Assert
        Assert.That(entered, Is.True);
        Assert.That(bus.Memory[0x1FD], Is.EqualTo(0x81));
        Assert.That(bus.Memory[0x1FC], Is.EqualTo(2));
    }

    [Test]
    public void txs_should_poll_before_the_dummy_read_and_use_the_new_stack_for_irq()
    {
        // Arrange
        byte[] instruction = [0x9A];

        // Act
        var early = fixture.RunWithIrq(instruction, 1);
        var late = fixture.RunWithIrq(instruction, 2);

        // Assert
        Assert.That(early[1], Is.EqualTo(new BusAccess(2, BusAccessKind.Read, 0x8001, 0x4C)));
        Assert.That(early[4], Is.EqualTo(new BusAccess(5, BusAccessKind.Write, 0x0100, 0x80)));
        Assert.That(early[5], Is.EqualTo(new BusAccess(6, BusAccessKind.Write, 0x01FF, 1)));
        Assert.That(early[6], Is.EqualTo(new BusAccess(7, BusAccessKind.Write, 0x01FE, 0x28)));
        Assert.That(late[^1].Address, Is.EqualTo(0x8003));
    }

    [Test]
    public void bpl_on_the_same_page_should_poll_irq_only_on_the_opcode_fetch()
    {
        // Arrange
        byte[] branch = [0x10, 0xFE];

        // Act
        var earlyTaken = fixture.RunWithIrq(branch, 1);
        var lateTaken = fixture.RunWithIrq(branch, 2);
        var earlySkipped = fixture.RunWithIrq(branch, 1, status: 0xA8);
        var lateSkipped = fixture.RunWithIrq(branch, 2, status: 0xA8);

        // Assert
        Assert.That(earlyTaken[6], Is.EqualTo(new BusAccess(7, BusAccessKind.Write, 0x01FC, 0)));
        Assert.That(earlyTaken[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(lateTaken.Count, Is.EqualTo(6));
        Assert.That(lateTaken[^1].Address, Is.EqualTo(0x8002));
        Assert.That(earlySkipped[5], Is.EqualTo(new BusAccess(6, BusAccessKind.Write, 0x01FC, 2)));
        Assert.That(lateSkipped[^1].Address, Is.EqualTo(0x8004));
    }

    [Test]
    public void bpl_crossing_a_page_should_poll_irq_again_before_the_page_fixup()
    {
        // Arrange
        byte[] branch = [0x10, 3, 0x4C, 0xFD, 0x80];

        // Act
        var early = fixture.RunWithIrq(branch, 3, 0x80FD);
        var late = fixture.RunWithIrq(branch, 4, 0x80FD);

        // Assert
        Assert.That(early[6], Is.EqualTo(new BusAccess(7, BusAccessKind.Write, 0x01FD, 0x81)));
        Assert.That(early[7], Is.EqualTo(new BusAccess(8, BusAccessKind.Write, 0x01FC, 2)));
        Assert.That(early[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(late[^1].Address, Is.EqualTo(0x8104));
    }
}
