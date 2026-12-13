using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class RecompiledProgramTests
{
    [Test]
    public void recompiled_program_should_store_the_accumulator_in_zero_page()
    {
        // Arrange
        var image = new NromImage();
        byte[] program = [0xA9, 0x2A, 0x85, 0x02, 0x4C, 0x04, 0x80];
        program.CopyTo(image.Bytes, image.ProgramStart);
        image.Bytes[0x400D] = 0x80;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var accesses = new List<string>();
        const int resetCycles = 7;
        var machine = new RecompiledMachine(cartridge);
        machine.BusAccessed += access =>
            accesses.Add($"{resetCycles + access.Cycle} {access.Kind} {access.Address:X4} {access.Value:X2}");
        var dendyTrace = File.ReadAllLines(Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-nrom.txt"));

        // Act
        var compilation = new NesPipeline().Compile(cartridge);
        var generated = new SourceCompiler().Compile(compilation.Source);
        generated.Step(machine);
        generated.Step(machine);
        generated.Step(machine);

        // Assert
        Assert.That(machine.Accumulator, Is.EqualTo(0x2A));
        Assert.That(machine.PeekZeroPage(0x02), Is.EqualTo(0x2A));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8004));
        Assert.That(machine.Cycles, Is.EqualTo(8));
        Assert.That(accesses, Is.EqualTo(dendyTrace), "NesHawk 2.11 Dendy, cycles 8-15");
        Assert.That(compilation.Instructions.Select(instruction => instruction.ProgramOffset), Is.EqualTo(new[] { 0, 2, 4 }));
    }

    [Test]
    public void generated_code_should_follow_jumps_and_update_negative_and_zero_flags()
    {
        // Arrange
        var image = new NromImage(2);
        image.Bytes[0x800C] = 0x10;
        image.Bytes[0x800D] = 0xC0;
        byte[] entry = [0x4C, 0x23, 0x81];
        byte[] loop = [0xA9, 0x80, 0x85, 0xFF, 0xA9, 0x00, 0x4C, 0x23, 0x81];
        entry.CopyTo(image.Bytes, image.ProgramStart + 0x4010);
        loop.CopyTo(image.Bytes, image.ProgramStart + 0x123);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var generated = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        generated.Step(machine);
        generated.Step(machine);
        generated.Step(machine);
        var afterStore = (machine.Negative, machine.Zero);
        generated.Step(machine);
        generated.Step(machine);

        // Assert
        Assert.That(afterStore, Is.EqualTo((true, false)));
        Assert.That((machine.Negative, machine.Zero), Is.EqualTo((false, true)));
        Assert.That(machine.Accumulator, Is.Zero);
        Assert.That(machine.PeekZeroPage(0xFF), Is.EqualTo(0x80));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8123));
        Assert.That(machine.Cycles, Is.EqualTo(13));
    }

    [Test]
    public void discovery_should_keep_mirrored_instruction_addresses_distinct()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] jump = [0x4C, 0x00, 0xC0];
        jump.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        var instructions = new NesPipeline().Compile(cartridge).Instructions;

        // Assert
        Assert.That(instructions.Select(instruction => instruction.Address), Is.EqualTo(new[] { 0x8000, 0xC000 }));
        Assert.That(instructions.Select(instruction => instruction.ProgramOffset), Is.EqualTo(new[] { 0, 0 }));
    }

    [Test]
    public void discovery_should_refuse_an_unknown_opcode_at_its_cpu_address()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0xC0;
        image.Bytes[image.ProgramStart] = 0xEA;
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        Action generate = () => new NesPipeline().Compile(cartridge);

        // Assert
        Assert.That(generate, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$EA").And.Message.Contains("$C000"));
    }

    [Test]
    public void discovery_should_refuse_a_jump_into_writable_ram()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] jump = [0x4C, 0x34, 0x02];
        jump.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);

        // Act
        Action generate = () => new NesPipeline().Compile(cartridge);

        // Assert
        Assert.That(generate, Throws.TypeOf<NotSupportedException>().With.Message.Contains("$0234"));
    }

    [Test]
    public void generated_program_should_reject_a_different_image_before_the_first_fetch()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] program = [0xA9, 0x2A, 0x4C, 0x00, 0x80];
        program.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var generated = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        image.Bytes[^1] = 1;
        var machine = new RecompiledMachine(NromCartridge.FromINes(image.Bytes));

        // Act
        Action run = () => generated.Step(machine);

        // Assert
        Assert.That(run, Throws.TypeOf<InvalidDataException>().With.Message.Contains("SHA-256"));
        Assert.That(machine.Cycles, Is.Zero);
        Assert.That(machine.ProgramCounter, Is.EqualTo(0x8000));
    }

    [Test]
    public void rom_byte_mismatch_should_stop_before_using_the_embedded_operand()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        image.Bytes[image.ProgramStart] = 0xA9;
        image.Bytes[image.ProgramStart + 1] = 0x2B;
        var machine = new RecompiledMachine(NromCartridge.FromINes(image.Bytes));
        var accesses = new List<BusAccess>();
        machine.BusAccessed += accesses.Add;

        // Act
        Action load = () => machine.LoadAccumulatorImmediate(0x2A);

        // Assert
        Assert.That(load, Throws.TypeOf<InvalidDataException>()
            .With.Message.Contains("$8001").And.Message.Contains("PRG $0001")
            .And.Message.Contains("expected $2A").And.Message.Contains("fetched $2B"));
        Assert.That(machine.Accumulator, Is.Zero);
        Assert.That(machine.Cycles, Is.EqualTo(2));
        Assert.That(accesses, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0x8000, 0xA9),
            new BusAccess(2, BusAccessKind.Read, 0x8001, 0x2B)
        }));
    }

    [Test]
    public void a_mismatched_opcode_should_stop_before_fetching_the_operand()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        image.Bytes[image.ProgramStart] = 0xA9;
        var machine = new RecompiledMachine(NromCartridge.FromINes(image.Bytes));

        // Act
        Action store = () => machine.StoreAccumulatorZeroPage(0x02);

        // Assert
        Assert.That(store, Throws.TypeOf<InvalidDataException>().With.Message.Contains("expected $85"));
        Assert.That(machine.Cycles, Is.EqualTo(1));
    }

    [Test]
    public void instruction_crossing_an_nrom_mirror_should_preserve_each_byte_origin()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400C] = 0xFF;
        image.Bytes[0x400D] = 0xBF;
        image.Bytes[image.ProgramStart + 0x3FFF] = 0x4C;
        image.Bytes[image.ProgramStart] = 0xFF;
        image.Bytes[image.ProgramStart + 1] = 0xBF;
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var machine = new RecompiledMachine(cartridge);

        // Act
        var compilation = new NesPipeline().Compile(cartridge);
        new SourceCompiler().Compile(compilation.Source).Step(machine);

        // Assert
        var jump = compilation.Instructions.Single();
        Assert.That(jump.ProgramOffset, Is.EqualTo(0x3FFF));
        Assert.That(jump.OperandOffset, Is.Zero);
        Assert.That(jump.HighOffset, Is.EqualTo(1));
        Assert.That(machine.ProgramCounter, Is.EqualTo(0xBFFF));
        Assert.That(machine.Cycles, Is.EqualTo(3));
    }

    [Test]
    public void dispatch_should_reject_a_remap_of_any_instruction_byte_even_if_values_match()
    {
        // Arrange
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        byte[] jump = [0x4C, 0x00, 0x80];
        jump.CopyTo(image.Bytes, image.ProgramStart);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var generated = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        ushort remapped = 0;
        var bus = new FlatBus
        {
            ImageSha256 = cartridge.ImageSha256,
            Map = address =>
            {
                if (address == remapped)
                {
                    return 0x2000;
                }
                return cartridge.ProgramOffset(address);
            }
        };
        jump.CopyTo(bus.Memory, 0x8000);
        var machine = new RecompiledMachine(bus, new CpuState(0x8000, 0xFD, 0, 0, 0, 0x24));

        // Act
        Action run = () => generated.Step(machine);

        // Assert
        for (remapped = 0x8000; remapped <= 0x8002; remapped++)
        {
            Assert.That(run, Throws.TypeOf<InvalidOperationException>().With.Message.Contains("$8000"));
            Assert.That(machine.Cycles, Is.Zero);
        }
    }
}
