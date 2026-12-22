using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime;
using GenesisRecompiler.Tests.Programs;
using GenesisRecompiler.Writing;

namespace GenesisRecompiler.Tests;

public sealed class OnDemandTests
{
    [Test]
    public void copied_code_should_validate_instructions_after_a_branch_over_inline_data()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x207C, 0x00FF, 0xF000, 0x227C, 0x0000, 0x0300, 0x20D9, 0x20D9)
            .Words(0x210, 0x31FC, 0x7009, 0xF004, 0x4EB9, 0x00FF, 0xF000, 0x60FE)
            .Words(0x300, 0x6002, 0x1234, 0x7005, 0x4E75);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(9);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }

    [Test]
    public void nested_exceptions_should_use_guest_frames_without_growing_the_host_stack()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x80, 0x210)
            .Words(0x200, 0x303C, 0x0200, 0x4E40, 0x4E75)
            .Words(0x210, 0x5340, 0x670C, 0x4E40, 0x5281, 0x4E73)
            .Words(0x220, 0x4E73);
        var devices = new StackMeasurements();
        var machine = new RecompiledMachine(new ProgramRuntimeMemory(rom.Bytes)) { Devices = devices, Status = 0x2700 };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var type = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var program = (IRecompiledProgram)Activator.CreateInstance(type, machine)!;

        // Act
        program.Run(0x200, 0x100);

        // Assert
        machine.DataRegisters[1].Should().Be(511);
        machine.AddressRegisters[7].Should().Be(0xFFFE00);
        devices.Depths.Single().Should().BeLessThan(256);
    }

    [Test]
    public void nested_subroutine_calls_should_use_the_emulated_stack_without_growing_the_host_stack()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x303C, 0x0200, 0x610A, 0x4E75)
            .Words(0x210, 0x5340, 0x670C, 0x61FA, 0x5281, 0x4E75)
            .Words(0x220, 0x4E75);
        var devices = new StackMeasurements();
        var machine = new RecompiledMachine(new ProgramRuntimeMemory(rom.Bytes)) { Devices = devices };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var type = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var program = (IRecompiledProgram)Activator.CreateInstance(type, machine)!;

        // Act
        program.Run(0x200, 0x100);

        // Assert
        machine.DataRegisters[1].Should().Be(511);
        machine.AddressRegisters[7].Should().Be(0xFFFE00);
        devices.Depths.Single().Should().BeLessThan(256);
    }

    [Test]
    public void on_demand_moves_should_read_a_patched_absolute_source_without_recompiling()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x21FC, 0x0001, 0x0002, 0x8100, 0x21FC, 0x3038, 0x8100, 0x8000)
            .Words(0x210, 0x31FC, 0x4E75, 0x8004, 0x4EB8, 0x8000, 0x3200)
            .Words(0x21C, 0x31FC, 0x8102, 0x8002, 0x4EB8, 0x8000, 0x60FE);
        var profile = new InstructionProfile();

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1, system => system.Machine.Profile = profile);

        // Assert
        console.Machine.DataRegisters[1].Should().Be(1);
        console.Machine.DataRegisters[0].Should().Be(2);
        profile.Compilations[0xFF8000].Should().Be(1);
    }

    [Test]
    public void on_demand_compilation_should_reuse_matching_versions_of_a_ram_instruction()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x21FC, 0xD07C, 0x0001, 0x8000, 0x31FC, 0x4E75, 0x8004)
            .Words(0x20E, 0x4EB8, 0x8000, 0x31FC, 0x0002, 0x8002, 0x4EB8, 0x8000)
            .Words(0x21C, 0x31FC, 0x0001, 0x8002, 0x4EB8, 0x8000, 0x60FE);
        var profile = new InstructionProfile();

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1, system => system.Machine.Profile = profile);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(4);
        profile.Visits[0xFF8000].Should().Be(3);
        profile.Compilations[0xFF8000].Should().Be(2);
        profile.Compilations[0xFF8004].Should().Be(1);
    }

    [Test]
    public void on_demand_quick_address_arithmetic_should_keep_upper_bits_and_condition_codes()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x227C, 0x00FF, 0x8000, 0x303C, 0x0280, 0x3040, 0x7000, 0x4E90, 0x60FE)
            .Words(0x280, 0x5849, 0x40C2, 0x5549, 0x4E75);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.AddressRegisters[1].Should().Be(0xFF8002);
        console.Machine.DataRegisters[2].Should().Be(0x2704);
        console.Machine.Status.Should().Be(0x2704);
    }

    [Test]
    public void indirect_jumps_between_generated_routines_should_use_constant_stack_space()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x70, 0x220)
            .Words(0x200, 0x701F, 0x323C, 0x220, 0x3041, 0x4ED0)
            .Words(0x220, 0x5340, 0x6702, 0x4ED0, 0x4E75);
        var devices = new StackMeasurements();
        var machine = new RecompiledMachine(new ProgramRuntimeMemory(rom.Bytes)) { Devices = devices };
        machine.AddressRegisters[7] = 0xFFFE00;
        machine.PushLong(0x100);
        var source = new RoutineWriter().Write(new RoutineDiscovery().Discover(rom.Bytes), "RecompiledProgram");
        var type = new InMemoryCompiler().Compile(source).GetType("RecompiledProgram", true)!;
        var program = (IRecompiledProgram)Activator.CreateInstance(type, machine)!;

        // Act
        program.Run(0x200, 0x100);

        // Assert
        devices.Depths.Should().HaveCount(31);
        (devices.Depths.Max() - devices.Depths.Min()).Should().BeLessThan(5);
        machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }

    private sealed class StackMeasurements : IRecompiledDevices
    {
        public List<int> Depths { get; } = [];

        public void Instruction(RecompiledMachine machine, uint address)
        {
            if (address == 0x220)
            {
                Depths.Add(new System.Diagnostics.StackTrace().FrameCount);
            }
        }

        public uint Read(RecompiledMachine machine, uint address, RecompiledSize size)
        {
            throw new InvalidOperationException();
        }

        public void Write(RecompiledMachine machine, uint address, RecompiledSize size, uint value)
        {
            throw new InvalidOperationException();
        }
    }

    [Test]
    public void console_should_recompile_modified_ram_instructions_before_calling_them_again()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x21FC, 0x7001, 0x4E75, 0x8000, 0x4EB8, 0x8000)
            .Words(0x20C, 0x31FC, 0x5280, 0x8000, 0x4EB8, 0x8000, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(2);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }

    [Test]
    public void console_should_compile_an_unseen_rom_loop_and_return_to_generated_code()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x303C, 0x0280, 0x3040, 0x4E90, 0x7407, 0x60FE)
            .Words(0x280, 0x7002, 0x7200, 0x5281, 0x51C8, 0xFFFC, 0x4E75);
        var map = new RoutineDiscovery().Discover(rom.Bytes);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        map.IsCode(0x280).Should().BeFalse();
        console.Machine.DataRegisters[1].Should().Be(3);
        console.Machine.DataRegisters[2].Should().Be(7);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }
}
