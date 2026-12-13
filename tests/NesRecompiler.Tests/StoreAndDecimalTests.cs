using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class StoreAndDecimalTests
{
    [Test]
    public void generated_sta_absolute_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x8D);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 3);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_sta_absolute_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0x8D);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void generated_cld_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xD8);

        // Act
        var count = vectors.CheckGenerated(instructionSize: 1);

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void reference_cld_should_match_all_nes6502_vectors()
    {
        // Arrange
        var vectors = new InstructionVectors(0xD8);

        // Act
        var count = vectors.CheckReference();

        // Assert
        Assert.That(count, Is.EqualTo(10000));
    }

    [Test]
    public void sta_absolute_should_write_to_mirrored_ram_on_the_fourth_cycle()
    {
        // Arrange
        var cartridge = Cartridge([0xA9, 0xA5, 0x8D, 0x02, 0x18, 0x4C, 0x05, 0x80]);
        var machine = new RecompiledMachine(cartridge);
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        program.Step(machine);
        var before = machine.State;
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        program.Step(machine);

        // Assert
        Assert.That(compilation.Instructions[1].HighOffset, Is.EqualTo(4));
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0xA5));
        Assert.That(machine.State, Is.EqualTo(before with { ProgramCounter = 0x8005 }));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(3, BusAccessKind.Read, 0x8002, 0x8D),
            new BusAccess(4, BusAccessKind.Read, 0x8003, 0x02),
            new BusAccess(5, BusAccessKind.Read, 0x8004, 0x18),
            new BusAccess(6, BusAccessKind.Write, 0x1802, 0xA5)
        }));
    }

    [Test]
    public void sta_absolute_should_refuse_unimplemented_ppu_writes()
    {
        // Arrange
        var cartridge = Cartridge([0x8D, 0x00, 0x20, 0x4C, 0x00, 0x80]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);

        // Act
        Action run = () => program.Step(machine);

        // Assert
        Assert.That(run, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$2000"));
    }

    [Test]
    public void cld_should_clear_only_decimal_and_read_the_next_opcode_without_consuming_it()
    {
        // Arrange
        var cartridge = Cartridge([0xD8, 0x4C, 0x00, 0x80]);
        var compilation = new NesPipeline().Compile(cartridge);
        var program = new SourceCompiler().Compile(compilation.Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bus.Memory[0x8000] = 0xD8;
        bus.Memory[0x8001] = 0x4C;
        var initial = new CpuState(0x8000, 0xFD, 0x5A, 0x12, 0x34, 0xEF);
        var machine = new RecompiledMachine(bus, initial);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        program.Step(machine);

        // Assert
        Assert.That(compilation.Instructions[0].OperandOffset, Is.Null);
        Assert.That(machine.State, Is.EqualTo(initial with { ProgramCounter = 0x8001, Status = 0xE7 }));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0x8000, 0xD8),
            new BusAccess(2, BusAccessKind.Read, 0x8001, 0x4C)
        }));
    }

    [Test]
    public void sta_absolute_should_poll_irq_after_the_high_byte_before_writing()
    {
        // Arrange
        byte[] instruction = [0x8D, 0x34, 0x12];

        // Act
        var early = RunWithIrq(instruction, 3);
        var late = RunWithIrq(instruction, 4);

        // Assert
        Assert.That(early[3], Is.EqualTo(new BusAccess(4, BusAccessKind.Write, 0x1234, 0x5A)));
        Assert.That(early[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(late[^1].Address, Is.EqualTo(0x8005));
    }

    [Test]
    public void cld_should_poll_irq_before_the_dummy_read_and_push_the_cleared_flag()
    {
        // Arrange
        byte[] instruction = [0xD8];

        // Act
        var early = RunWithIrq(instruction, 1);
        var late = RunWithIrq(instruction, 2);

        // Assert
        Assert.That(early[6], Is.EqualTo(new BusAccess(7, BusAccessKind.Write, 0x01FB, 0x20)));
        Assert.That(early[^1].Address, Is.EqualTo(0xFFFF));
        Assert.That(late[^1].Address, Is.EqualTo(0x8003));
    }

    [Test]
    public void cld_and_sta_absolute_should_match_the_dendy_trace()
    {
        // Arrange
        var cartridge = Cartridge([0xD8, 0xA9, 0xA5, 0x8D, 0x02, 0x18, 0x4C, 0x06, 0x80]);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<string>();
        const int resetCycles = 7;
        machine.BusAccessed += access =>
            trace.Add($"{resetCycles + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-sta-cld.txt");

        // Act
        program.Step(machine);
        program.Step(machine);
        program.Step(machine);

        // Assert
        Assert.That(trace, Is.EqualTo(File.ReadAllLines(path)));
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0xA5));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8006));
    }

    [Test]
    public void sta_absolute_should_fetch_the_high_byte_across_the_end_of_the_flat_bus()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFE] = 0x8D;
        bus.Memory[0xFFFF] = 0xFF;
        bus.Memory[0] = 0xFF;
        var machine = new RecompiledMachine(bus, new CpuState(0xFFFE, 0xFD, 0x42, 0, 0, 0x20));
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.StoreAccumulatorAbsolute(0xFFFF);

        // Assert
        Assert.That(machine.ProgramCounter, Is.EqualTo(1));
        Assert.That(bus.Memory[0xFFFF], Is.EqualTo(0x42));
        Assert.That(trace[2], Is.EqualTo(new BusAccess(3, BusAccessKind.Read, 0, 0xFF)));
        Assert.That(trace[3], Is.EqualTo(new BusAccess(4, BusAccessKind.Write, 0xFFFF, 0x42)));
    }

    [Test]
    public void cld_at_the_end_of_the_flat_bus_should_read_address_zero()
    {
        // Arrange
        var bus = new FlatBus();
        bus.Memory[0xFFFF] = 0xD8;
        bus.Memory[0] = 0xEA;
        var machine = new RecompiledMachine(bus, new CpuState(0xFFFF, 0xFD, 0, 0, 0, 0x28));
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        machine.ClearDecimal();

        // Assert
        Assert.That(machine.ProgramCounter, Is.Zero);
        Assert.That(trace[1], Is.EqualTo(new BusAccess(2, BusAccessKind.Read, 0, 0xEA)));
    }

    private List<BusAccess> RunWithIrq(byte[] instruction, int cycle)
    {
        byte[] bytes = [.. instruction, 0x4C, 0, 0x80];
        var cartridge = Cartridge(bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bytes.CopyTo(bus.Memory, 0x8000);
        var machine = new RecompiledMachine(bus, new CpuState(0x8000, 0xFD, 0x5A, 0, 0, 0x28));
        var trace = new List<BusAccess>();
        machine.BusAccessed += access =>
        {
            trace.Add(access);
            bus.IrqAsserted = access.Cycle >= cycle;
        };
        program.Step(machine);
        program.Step(machine);
        return trace;
    }

    private NromCartridge Cartridge(byte[] program)
    {
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        program.CopyTo(image.Bytes, image.ProgramStart);
        return NromCartridge.FromINes(image.Bytes);
    }
}
