using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class CartridgeBankTests
{
    [Test]
    public void code_in_expansion_ram_should_recompile_after_a_word_is_replaced()
    {
        // Arrange
        var rom = new HandAssembledRom(0x20000)
            .Long(0, 0x420600)
            .Long(4, 0x200)
            .Words(0x200, 0x23FC, 0x7003, 0x4E75, 0x0042, 0x0058, 0x4EB9, 0x0042, 0x0058)
            .Words(0x210, 0x2200, 0x33FC, 0x7009, 0x0042, 0x0058, 0x4EB9, 0x0042, 0x0058, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters.Take(2).Should().Equal(9u, 3u);
        console.Machine.AddressRegisters[7].Should().Be(0x420600);
    }

    [Test]
    public void writing_a_bank_before_any_shift_register_should_switch_code_at_an_existing_entry()
    {
        // Arrange
        var rom = new HandAssembledRom(0x200000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x13FC, 1, 0x0070, 0x0001, 0x4EB9, 0, 0x0400, 0x60FE)
            .Words(0x400, 0x7003, 0x4E75)
            .Words(0x820E, 0x60FE)
            .Words(0x8400, 0x7009, 0x4E75);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(9);
    }

    [Test]
    public void switched_half_megabyte_pages_should_run_the_selected_code_then_restore_the_original_page()
    {
        // Arrange
        var rom = new HandAssembledRom(0x480000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x13FC, 8, 0x00A1, 0x30FD, 0x4EB9, 0x0030, 0x0000, 0x2200)
            .Words(0x210, 0x13FC, 6, 0x00A1, 0x30FD, 0x4EB9, 0x0030, 0x0000, 0x60FE)
            .Words(0x300000, 0x7003, 0x4E75)
            .Words(0x400000, 0x7009, 0x4E75);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters.Take(2).Should().Equal(3u, 9u);
    }

    [Test]
    public void shift_register_boards_should_select_32k_rom_banks_for_reads()
    {
        // Arrange
        var rom = new HandAssembledRom(0x200000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x60FE)
            .Words(0x400, 0x1280)
            .Words(0x10400, 0x4840);
        var bus = new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;

        // Act
        bus.WriteByte(0x600001, 0xCA, M68000AccessKind.Write, true);
        bus.WriteByte(0x700001, 2, M68000AccessKind.Write, true);
        var selected = bus.ReadWord(0x400, M68000AccessKind.Read, true);
        bus.WriteByte(0x700001, 0, M68000AccessKind.Write, true);

        // Assert
        selected.Should().Be(0x4840);
        bus.ReadWord(0x400, M68000AccessKind.Read, true).Should().Be(0x1280);
    }

    [Test]
    public void boot_block_should_supply_reset_vectors_until_fixed_banks_are_latched()
    {
        // Arrange
        var rom = new HandAssembledRom(0x80000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x7001, 0x60FE)
            .Long(0x40004, 0x400)
            .Words(0x40400, 0x7209, 0x60FE)
            .Long(0x7E000, 0xFFFE00)
            .Long(0x7E004, 0x7E200)
            .Long(0x7E100, 0x53454741)
            .Words(0x7E200, 0x7007, 0x13FC, 2, 0x0040, 0x2000, 0x13FC, 2, 0x0040, 0x4000)
            .Words(0x7E212, 0x13FC, 1, 0x0040, 0x0000, 0x2078, 0x0004, 0x4ED0);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters.Take(2).Should().Equal(7u, 9u);
    }

    [Test]
    public void external_work_ram_should_preserve_words_in_the_expansion_window()
    {
        // Arrange
        var rom = new HandAssembledRom(0x20000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x23FC, 0x1265, 0xABCD, 0x0042, 0x0000, 0x2039, 0x0042, 0x0000, 0x60FE);

        // Act
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        console.Machine.DataRegisters[0].Should().Be(0x1265ABCDu);
    }
}
