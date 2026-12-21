using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class FullProgramTests
{
    private readonly InstructionFixture fixture = new();

    [Test]
    public void full_program_should_run_modified_internal_ram_through_a_mirror_and_return_to_rom()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x20, 0, 0x0A, 0x4C, 0, 0x80]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = Compile(cartridge);
        console.Write(0x0200, 0xA9);
        console.Write(0x0201, 0x38);
        console.Write(0x0202, 0x85);
        console.Write(0x0203, 0x20);
        console.Write(0x0204, 0x60);
        var accesses = new List<BusAccess>();
        console.Cpu.BusAccessed += accesses.Add;

        // Act
        Step(console, program, 5);
        var first = console.Peek(0x20);
        console.Write(0x0201, 0x71);
        Step(console, program, 4);

        // Assert
        Assert.That(first, Is.EqualTo(0x38));
        Assert.That(console.Peek(0x20), Is.EqualTo(0x71));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x8003));
        Assert.That(console.Cpu.Cycles, Is.EqualTo(37));
        Assert.That(accesses.Where(access => access.Address == 0x0A01).Select(access => access.Value),
            Is.EqualTo(new byte[] { 0x38, 0x71 }));
    }

    [Test]
    public void full_program_should_bind_rom_after_an_indirect_jump_and_execute_unofficial_code_in_cartridge_ram()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x6C, 0x20, 0, 0x02, 0x4C, 0, 0x68]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = Compile(cartridge);
        console.Write(0x20, 4);
        console.Write(0x21, 0x80);
        console.Write(0x6800, 0xAB);
        console.Write(0x6801, 0x56);
        console.Write(0x6802, 0x87);
        console.Write(0x6803, 0x19);

        // Act
        Step(console, program, 4);

        // Assert
        Assert.That(console.Peek(0x19), Is.EqualTo(0x46));
        Assert.That(console.Cpu.State.X, Is.EqualTo(0x46));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0x6804));
        Assert.That(console.Cpu.Cycles, Is.EqualTo(13));
    }

    [Test]
    public void full_program_should_fetch_a_split_operand_from_the_live_bank()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[6] = 0x40;
        Array.Fill(image.Bytes, (byte)2, 16, 32768);
        image.Bytes[16 + 8190] = 0x4C;
        image.Bytes[16 + 8191] = 0x34;
        image.Bytes[16 + 8192] = 0x81;
        image.Bytes[16 + 16384] = 0x94;
        image.Bytes[16 + 32764] = 0xFE;
        image.Bytes[16 + 32765] = 0x9F;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var first = DendyConsole.PowerOn(cartridge);
        var second = DendyConsole.PowerOn(cartridge);
        var program = Compile(cartridge);
        second.Write(0x8000, 7);
        second.Write(0x8001, 2);

        // Act
        program.Step(first.Cpu);
        program.Step(second.Cpu);

        // Assert
        Assert.That(first.Cpu.ProgramCounter, Is.EqualTo(0x8134));
        Assert.That(second.Cpu.ProgramCounter, Is.EqualTo(0x9434));
        Assert.That(second.Cpu.Cycles, Is.EqualTo(3));
    }

    [Test]
    public void standalone_mmc3_should_reach_a_late_frame_mask_when_only_mapper_interrupts_are_serviced()
    {
        // Arrange
        var cartridge = WaitingGame([0x8D, 0, 0xE0, 0x40]);
        var console = DendyConsole.PowerOn(cartridge, true);
        var program = Compile(cartridge);

        // Act
        for (var frame = 0; frame < 10; frame++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(console.Peek(2), Is.EqualTo(0x39));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0xE014));
    }

    [Test]
    public void standalone_mmc3_should_leave_frame_interrupts_enabled_when_the_handler_acknowledges_them()
    {
        // Arrange
        var cartridge = WaitingGame([0xAD, 0x15, 0x40, 0xE6, 3, 0x8D, 0, 0xE0, 0x40]);
        var console = DendyConsole.PowerOn(cartridge, true);
        var program = Compile(cartridge);

        // Act
        for (var frame = 0; frame < 10; frame++)
        {
            console.RunFrame(program);
        }

        // Assert
        Assert.That(console.Peek(3), Is.GreaterThan(0));
        Assert.That(console.Peek(2), Is.EqualTo(0x39));
    }

    private NromCartridge WaitingGame(byte[] handler)
    {
        var image = new NromImage(2).Bytes;
        image[6] = 0x40;
        byte[] program = [
            0x58, 0xA0, 4, 0xAD, 2, 0x20, 0x10, 0xFB, 0x88, 0xD0, 0xF8,
            0xA9, 0xC0, 0x8D, 0x17, 0x40, 0xA9, 0x39, 0x85, 2, 0x4C, 0x14, 0xE0];
        program.CopyTo(image, 16 + 0x6000);
        handler.CopyTo(image, 16 + 0x6100);
        new byte[] { 0, 0xE0, 0, 0xE1 }.CopyTo(image, 16 + 0x7FFC);
        return NromCartridge.FromINes(image);
    }

    [Test]
    public void full_program_should_reject_jam_and_io_without_read_side_effects()
    {
        // Arrange
        var cartridge = fixture.Cartridge([0x4C, 0, 0x02]);
        var console = DendyConsole.PowerOn(cartridge);
        var program = Compile(cartridge);
        console.Write(0x0200, 0xD2);
        program.Step(console.Cpu);

        // Act
        var jam = Assert.Throws<InvalidOperationException>(() => program.Step(console.Cpu));
        console.Write(0x0200, 0x4C);
        console.Write(0x0201, 0x02);
        console.Write(0x0202, 0x20);
        program.Step(console.Cpu);
        var outside = Assert.Throws<InvalidOperationException>(() => program.Step(console.Cpu));

        // Assert
        Assert.That(jam!.Message, Does.Contain("JAM").And.Contain("$D2").And.Contain("$0200"));
        Assert.That(outside!.Message, Does.Contain("$2002"));
        Assert.That(console.Cpu.Cycles, Is.EqualTo(6));
    }

    [Test]
    public void full_program_should_check_image_identity_before_dispatch()
    {
        // Arrange
        var program = Compile(fixture.Cartridge([0xEA]));
        var other = DendyConsole.PowerOn(fixture.Cartridge([0x18]));

        // Act
        var mismatch = Assert.Throws<InvalidDataException>(() => program.Step(other.Cpu));

        // Assert
        Assert.That(mismatch!.Message, Does.Contain("SHA-256 mismatch"));
        Assert.That(other.Cpu.Cycles, Is.Zero);
    }

    [Test]
    public void full_program_should_compile_two_mebibytes_of_distinct_program_bindings()
    {
        // Arrange
        var image = new NromImage(128);
        image.Bytes[6] = 0x40;
        new Random(17).NextBytes(image.Bytes.AsSpan(16, 2097152));
        image.Bytes[16 + 2097152 - 4] = 0;
        image.Bytes[16 + 2097152 - 3] = 0xE0;
        image.Bytes[16 + 2097152 - 8192] = 0xA9;
        image.Bytes[16 + 2097152 - 8191] = 0xBA;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var console = DendyConsole.PowerOn(cartridge);

        // Act
        var program = Compile(cartridge);
        program.Step(console.Cpu);

        // Assert
        Assert.That(console.Cpu.Accumulator, Is.EqualTo(0xBA));
        Assert.That(console.Cpu.ProgramCounter, Is.EqualTo(0xE002));
    }

    private IRecompiledProgram Compile(NromCartridge cartridge)
    {
        var source = new NesPipeline().CompileFullGame(cartridge);
        return new SourceCompiler().Compile(source);
    }

    private void Step(DendyConsole console, IRecompiledProgram program, int steps)
    {
        for (var step = 0; step < steps; step++)
        {
            program.Step(console.Cpu);
        }
    }
}
