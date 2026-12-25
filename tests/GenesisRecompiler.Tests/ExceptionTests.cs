using FluentAssertions;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class ExceptionTests
{
    [Test]
    public void ram_code_should_dispatch_line_and_zero_divide_exceptions_then_resume()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x14, 0x240)
            .Long(0x28, 0x260)
            .Long(0x2C, 0x280)
            .Words(0x200, 0x21FC, 0xA123, 0xFF32, 0x8000, 0x21FC, 0x80C0, 0x81C0, 0x8004)
            .Words(0x210, 0x31FC, 0x4E75, 0x8008, 0x4EB8, 0x8000, 0x7807, 0x60FE)
            .Words(0x240, 0x5281, 0x4E73)
            .Words(0x260, 0x242F, 0x0002, 0x54AF, 0x0002, 0x4E73)
            .Words(0x280, 0x262F, 0x0002, 0x54AF, 0x0002, 0x4E73);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters.Take(5).Should().Equal(0u, 2u, 0xFF8000u, 0xFF8002u, 7u);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }

    [Test]
    public void line_a_and_line_f_should_stack_the_opcode_address_and_allow_the_handler_to_advance_it()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x28, 0x240)
            .Long(0x2C, 0x260)
            .Words(0x200, 0xA123, 0xFF32, 0x7403, 0x4E75)
            .Words(0x240, 0x202F, 0x0002, 0x54AF, 0x0002, 0x4E73)
            .Words(0x260, 0x222F, 0x0002, 0x54AF, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers.Take(3).Should().Equal(0x200u, 0x202u, 3u);
    }

    [Test]
    public void zero_divisors_should_trap_after_reading_the_source_once_and_resume_at_the_next_instruction()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Long(0x14, 0x240)
            .Words(0x200, 0x207C, 0x00FF, 0x8000, 0x7007, 0x80D8, 0x81FC, 0x0000, 0x4E75)
            .Words(0x240, 0x5281, 0x242F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers.Take(3).Should().Equal(7u, 2u, 0x20Eu);
        outcome.Registers[8].Should().Be(0xFF8002);
    }

    [Test]
    public void stop_should_wait_for_an_enabled_interrupt_and_resume_after_its_immediate()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x78, 0x240)
            .Words(0x200, 0x33FC, 0x8124, 0x00C0, 0x0004, 0x4E72, 0x2000, 0x2200, 0x60FE)
            .Words(0x240, 0x5280, 0x242F, 0x0002, 0x4E73);
        var values = new List<uint>();

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 2, _ => { }, frame => values.Add(frame.Machine.DataRegisters[1]));

        // Assert
        values.Should().Equal(0u, 1u);
        console.Machine.DataRegisters[2].Should().Be(0x20C);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFE00);
    }

    [Test]
    public void reset_should_reset_external_devices_and_continue_with_the_same_registers()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(4, 0x200)
            .Words(0x200, 0x33FC, 0x0100, 0x00A1, 0x1200, 0x7005, 0x4E70, 0x5280, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(6);
        console.Bus.Z80ResetReleased.Should().BeFalse();
    }

    [Test]
    public void rte_should_resume_at_an_instruction_inside_a_straight_line_block()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x80, 0x240)
            .Words(0x200, 0x7005, 0x4E40, 0x7000, 0x5280, 0x4E75)
            .Words(0x240, 0x54AF, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(6);
    }

    [Test]
    public void chk_should_accept_zero_and_the_upper_bound_using_only_the_low_word()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x18, 0x240)
            .Words(0x200, 0x203C, 0xFFFF, 0x0005, 0x7200, 0x44FC, 0x001F)
            .Words(0x20C, 0x4380, 0x40C2, 0x41BC, 0x0005, 0x40C3, 0x4E75)
            .Words(0x240, 0x5284, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0xFFFF0005u);
        outcome.Registers[2].Should().Be(0x2710u);
        outcome.Registers[3].Should().Be(0x2710u);
        outcome.Registers[4].Should().Be(0u);
    }

    [Test]
    public void chk_should_stack_the_sign_and_next_pc_and_resume_after_the_handler()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x18, 0x240)
            .Words(0x200, 0x70FF, 0x41BC, 0x0005, 0x40C1, 0x7006, 0x41BC, 0x0005, 0x40C2, 0x4E75)
            .Words(0x240, 0x5283, 0x282F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[1].Should().Be(0x2708u);
        outcome.Registers[2].Should().Be(0x2700u);
        outcome.Registers[3].Should().Be(2u);
        outcome.Registers[4].Should().Be(0x20Eu);
    }

    [Test]
    public void chk_should_increment_an_odd_operand_once_and_enter_the_address_error_handler()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x0C, 0x240)
            .Words(0x200, 0x207C, 0x00FF, 0x0001, 0x4198, 0x4E75)
            .Words(0x240, 0x301F, 0x221F, 0x341F, 0x262F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x4195u);
        outcome.Registers[1].Should().Be(0xFF0001u);
        outcome.Registers[2].Should().Be(0x4198u);
        outcome.Registers[3].Should().Be(0x208u);
        outcome.Registers[8].Should().Be(0xFF0003u);
    }

    [Test]
    public void trace_should_follow_an_instruction_that_clears_the_trace_flag()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x24, 0x260)
            .Words(0x200, 0x46FC, 0xA700, 0x027C, 0x7FFF, 0x4E75)
            .Words(0x260, 0x3017, 0x222F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x2700u);
        outcome.Registers[1].Should().Be(0x208u);
    }

    [Test]
    public void rte_should_retry_the_faulting_instruction_when_the_privilege_handler_restores_supervisor_mode()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x20, 0x260)
            .Words(0x200, 0x487A, 0x003E, 0x3F3C, 0x2704, 0x46FC, 0x0000, 0x4E73)
            .Words(0x240, 0x40C1, 0x4E75)
            .Words(0x260, 0x202F, 0x0002, 0x0057, 0x2000, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x20Cu);
        outcome.Registers[1].Should().Be(0x2704u);
    }

    [Test]
    public void rte_should_trace_the_first_instruction_after_restoring_the_trace_flag()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x80, 0x240)
            .Long(0x24, 0x260)
            .Words(0x200, 0x4E40, 0x7005, 0x5280, 0x4E75)
            .Words(0x240, 0x0057, 0x8000, 0x4E73)
            .Words(0x260, 0x222F, 0x0002, 0x2400, 0x0257, 0x7FFF, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(6u);
        outcome.Registers[1].Should().Be(0x204u);
        outcome.Registers[2].Should().Be(5u);
    }

    [Test]
    public void rte_should_stack_the_odd_fetch_address_and_restored_status_before_entering_vector_three()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x80, 0x240)
            .Long(0x0C, 0x260)
            .Words(0x200, 0x4E40, 0x4E75)
            .Words(0x240, 0x52AF, 0x0002, 0x4E73)
            .Words(0x260, 0x301F, 0x221F, 0x341F, 0x3617, 0x282F, 0x0002)
            .Words(0x26C, 0x2F7C, 0x0000, 0x0202, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x4E76u);
        outcome.Registers[1].Should().Be(0x203u);
        outcome.Registers[2].Should().Be(0x4E73u);
        outcome.Registers[3].Should().Be(0x2700u);
        outcome.Registers[4].Should().Be(0x246u);
    }

    [Test]
    public void trap_should_stack_user_status_and_next_pc_on_the_supervisor_stack_and_return_through_rte()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0xBC, 0x240)
            .Long(0x80, 0x260)
            .Words(0x200, 0x207C, 0x00FF, 0x1000, 0x4E60, 0x46FC, 0x0015, 0x4E4F)
            .Words(0x20E, 0x40C0, 0x220F, 0x4E40, 0x4E75)
            .Words(0x240, 0x3417, 0x262F, 0x0002, 0x280F, 0x4E73)
            .Words(0x260, 0x0057, 0x2000, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(0x0015u);
        outcome.Registers[1].Should().Be(0xFF1000u);
        outcome.Registers[2].Should().Be(0x0015u);
        outcome.Registers[3].Should().Be(0x20Eu);
        outcome.Registers[4].Should().Be(0xFFFDF6u);
    }

    [Test]
    public void trapv_should_enter_vector_seven_only_when_overflow_is_set()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0x04, 0x200)
            .Long(0x1C, 0x240)
            .Words(0x200, 0x4E76, 0x44FC, 0x0002, 0x4E76, 0x40C1, 0x4E75)
            .Words(0x240, 0x5280, 0x242F, 0x0002, 0x4E73);

        // Act
        var outcome = new ProgramComparison().Run(rom.Bytes);

        // Assert
        outcome.Difference.Should().BeNull();
        outcome.Registers[0].Should().Be(1u);
        outcome.Registers[1].Should().Be(0x2702u);
        outcome.Registers[2].Should().Be(0x208u);
    }

    [TestCase(0x3039, 0x3035, 0x2700)]
    [TestCase(0x33C0, 0x33C5, 0x2704)]
    public void odd_word_access_should_enter_the_address_error_handler_of_the_game(int opcode, int accessStatus, int savedStatus)
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0xC, 0x240)
            .Words(0x200, (ushort)opcode, 0x00FF, 0x8001, 0x60FE)
            .Words(0x240, 0x3217, 0x242F, 0x0002, 0x362F, 0x0006, 0x382F, 0x0008, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters.Take(5).Should().Equal(0u, (uint)accessStatus, 0xFF8001u, (uint)opcode, (uint)savedStatus);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFDF2);
    }

    [Test]
    public void odd_word_access_without_a_handler_should_still_stop_the_program()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x3039, 0x00FF, 0x8001, 0x60FE);

        // Act
        var run = () => new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        run.Should().Throw<GenesisRecompiler.Runtime.RecompiledAddressError>();
    }
}
