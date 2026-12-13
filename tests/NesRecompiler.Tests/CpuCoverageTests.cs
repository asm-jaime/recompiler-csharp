using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class CpuCoverageTests
{
    private readonly InstructionFixture fixture = new();

    [Test]
    public void reference_should_reject_undocumented_opcodes_before_operand_access()
    {
        // Arrange
        var cpu = new Reference.ReferenceCpu();
        var reads = 0;

        // Act
        Action execute = () => cpu.Step(address =>
        {
            reads++;
            return 0x02;
        }, (_, _) => Assert.Fail("Unexpected write"));

        // Assert
        Assert.That(execute, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$02"));
        Assert.That(reads, Is.EqualTo(1));
    }

    [Test]
    public void nop_should_read_the_next_opcode_on_cycle_two_without_changing_any_flags()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xEA, 0x4C, 0, 0x80]);
        var machine = new RecompiledMachine(cartridge);
        var initial = machine.State;
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        program.Step(machine);

        // Assert
        Assert.That(machine.State, Is.EqualTo(initial with { ProgramCounter = 0x8001 }));
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0x8000, 0xEA),
            new BusAccess(2, BusAccessKind.Read, 0x8001, 0x4C)
        }));
    }

    [Test]
    public void generated_loop_should_copy_a_table_through_indexed_indirect_addresses()
    {
        // Arrange
        byte[] bytes = [
            0xA2, 0xFF, 0x8E, 0x10, 0, 0xA2, 0x01, 0x86, 0x11, 0xA0, 2,
            0xB9, 0x16, 0x80, 0x91, 0x10, 0x88, 0x10, 0xF8, 0x4C, 0x13, 0x80,
            0x17, 0xC0, 0x48];
        var cartridge = fixture.Cartridge(bytes);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        for (var step = 0; step < 17; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8013));
        Assert.That(machine.State.Y, Is.EqualTo(0xFF));
        Assert.That(trace.Where(access => access.Kind == BusAccessKind.Write)
            .Select(access => (access.Address, access.Value)), Is.EqualTo(new (ushort, byte)[]
            { (0x10, 0xFF), (0x11, 1), (0x201, 0x48), (0x200, 0xC0), (0x1FF, 0x17) }));
    }

    [Test]
    public void indirect_jump_should_wrap_the_pointer_within_its_page_and_end_discovery()
    {
        // Arrange
        var bytes = new byte[0x201];
        new byte[] { 0x6C, 0xFF, 0x81 }.CopyTo(bytes, 0);
        bytes[0x100] = 0x88;
        bytes[0x1FF] = 0xAB;
        bytes[0x200] = 0xC0;
        var cartridge = fixture.Cartridge(bytes);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var compilation = new NesPipeline().Compile(cartridge);
        new SourceCompiler().Compile(compilation.Source).Step(machine);

        // Assert
        Assert.That(compilation.Instructions, Has.Count.EqualTo(1));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x88AB));
        Assert.That(machine.Cycles, Is.EqualTo(5));
    }

    [Test]
    public void generated_alu_should_ignore_decimal_mode_and_branch_on_overflow()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xF8, 0x18, 0xA9, 0x49, 0x69, 0x51, 0x70, 2,
            0xA9, 0, 0x85, 2, 0x4C, 12, 0x80]);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        for (var step = 0; step < 6; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(machine.PeekZeroPage(2), Is.EqualTo(0x9A));
        Assert.That(machine.State.Status, Is.EqualTo(0xEC));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x800C));
    }

    [Test]
    public void indexed_increment_should_write_the_original_byte_then_the_result()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0xA2, 1, 0xA9, 0xFF, 0x85, 1, 0xFE, 0, 0, 0x4C, 9, 0x80]);
        var machine = new RecompiledMachine(cartridge);
        var trace = new List<BusAccess>();
        machine.BusAccessed += trace.Add;

        // Act
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        for (var step = 0; step < 4; step++)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(trace[^2], Is.EqualTo(new BusAccess(13, BusAccessKind.Write, 1, 0xFF)));
        Assert.That(trace[^1], Is.EqualTo(new BusAccess(14, BusAccessKind.Write, 1, 0)));
        Assert.That(machine.Zero, Is.True);
    }
}
