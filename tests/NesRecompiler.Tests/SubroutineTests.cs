using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class SubroutineTests
{
    private readonly InstructionFixture fixture = new();

    [Test]
    public void generated_jsr_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x20);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 3);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_jsr_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x20);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void generated_rts_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x60);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 1);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_rts_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x60);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void jsr_and_rts_should_match_dendy_except_for_the_documented_stack_read()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x20, 8, 0x80, 0x85, 2, 0x4C, 5, 0x80, 0xA9, 0x42, 0x60]);
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<string>();
        machine.BusAccessed += access => trace.Add($"{7 + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-jsr-rts.txt");
        var dendy = File.ReadAllLines(path);

        // Act
        program.Step(machine);
        var called = machine.State;
        program.Step(machine);
        program.Step(machine);
        var returned = machine.State;
        program.Step(machine);

        // Assert
        Assert.That(compilation.Instructions.Select(i => i.Address), Is.EquivalentTo(
            new[] { 0x8000, 0x8003, 0x8005, 0x8008, 0x800A }));
        Assert.That(called, Is.EqualTo(new CpuState(0x8008, 0xFB, 0, 0, 0, 0x24)));
        Assert.That(returned, Is.EqualTo(new CpuState(0x8003, 0xFD, 0x42, 0, 0, 0x24)));
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0x42));
        Assert.That(dendy[2], Is.EqualTo("10 Read 8002 80"));
        Assert.That(trace[2], Is.EqualTo("10 Read 01FD 00"));
        Assert.That(trace.Count, Is.EqualTo(dendy.Length));
        Assert.That(trace.Where((line, index) => line != dendy[index]), Is.EqualTo(new[] { "10 Read 01FD 00" }));
    }

    [Test]
    public void mirrored_jsr_should_push_its_own_cpu_address()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x20, 6, 0x80, 0x4C, 0, 0xC0, 0x60]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);
        var writes = new List<ushort>();
        machine.BusAccessed += access =>
        {
            if (access.Kind == BusAccessKind.Write)
            {
                writes.Add(access.Value);
            }
        };

        // Act
        for (var step = 0; step < 5; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(writes, Is.EqualTo(new[] { 0x80, 2, 0xC0, 2 }));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0xC003));
    }

    [Test]
    public void rts_should_follow_a_modified_return_on_a_wrapped_stack()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xA2, 0, 0x9A, 0x20, 0x0B, 0x80, 0xA9, 0xFF, 0x4C, 8, 0x80,
            0xA9, 7, 0x8D, 0xFF, 1, 0x60]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);

        // Act
        for (var step = 0; step < 7; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(machine.State, Is.EqualTo(new CpuState(0x8008, 0, 7, 0, 0, 0x24)));
    }

    [Test]
    public void jsr_should_poll_irq_before_fetching_the_high_byte()
    {
        // Arrange
        byte[] call = [0x20, 3, 0x80];

        // Act
        var early = fixture.RunWithIrq(call, 5);
        var late = fixture.RunWithIrq(call, 6);

        // Assert
        Assert.That(early[8], Is.EqualTo(new BusAccess(9, BusAccessKind.Write, 0x1FB, 0x80)));
        Assert.That(early[9], Is.EqualTo(new BusAccess(10, BusAccessKind.Write, 0x1FA, 3)));
        Assert.That(early[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(late[^1].Address, Is.EqualTo(0x8005));
    }

    [Test]
    public void rts_should_poll_irq_before_the_final_dummy_read_and_wrap_the_pc()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x60]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bus.Memory[0x8000] = 0x60;
        bus.Memory[0x01FE] = 0xFF;
        bus.Memory[0x01FF] = 0xFF;
        var initial = new CpuState(0x8000, 0xFD, 0, 0, 0, 0x20);
        var early = new RecompiledMachine(bus, initial);
        var late = new RecompiledMachine(bus, initial);
        early.BusAccessed += access => bus.IrqAsserted = access.Cycle == 5;
        late.BusAccessed += access => bus.IrqAsserted = access.Cycle == 6;

        // Act
        program.Step(early);
        program.Step(late);

        // Assert
        Assert.That(early.ProgramCounter, Is.Zero);
        Assert.That(early.TryEnterIrq(), Is.True);
        Assert.That(late.TryEnterIrq(), Is.False);
    }
}
