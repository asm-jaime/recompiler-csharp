using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class CartridgeTests
{
    [Test]
    public void cartridge_word_latches_should_shift_the_written_low_byte_on_read()
    {
        // Arrange
        var bus = Bus();

        // Act
        var initial = bus.ReadWord(0xA13000, M68000AccessKind.Read, true);
        bus.WriteWord(0xA13000, 0x3456, M68000AccessKind.Write, true);
        bus.WriteWord(0xA13002, 0x0002, M68000AccessKind.Write, true);
        bus.WriteWord(0xA1303E, 0x003E, M68000AccessKind.Write, true);

        // Assert
        initial.Should().Be(0);
        bus.ReadWord(0xA13000, M68000AccessKind.Read, true).Should().Be(0x2B);
        bus.ReadWord(0xA13002, M68000AccessKind.Read, true).Should().Be(1);
        bus.ReadWord(0xA1303E, M68000AccessKind.Read, true).Should().Be(0x1F);
    }

    [Test]
    public void download_header_should_boot_at_the_shared_startup_vector()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0x444E4C44)
            .Long(4, 0)
            .Long(12, 0x200)
            .Long(16, 0x200)
            .Long(20, 0x200)
            .Words(0x200, 0x4FF8, 0xFFFC, 0x7007, 0x60FE);

        // Act
        var map = new RoutineDiscovery().Discover(rom.Bytes);
        var console = new ConsoleProgram().RunFrames(rom.Bytes, 1);

        // Assert
        map.Routines.Single(routine => routine.Entry == 0x200).Source.Should().Be(EntrySource.Reset);
        console.Machine.DataRegisters[0].Should().Be(7);
        console.Machine.AddressRegisters[7].Should().Be(0xFFFFFFFC);
    }

    [Test]
    public void cartridge_bus_should_latch_paired_byte_registers_and_transform_shift_register_data()
    {
        // Arrange
        var bus = Bus();
        var results = new List<byte>();

        // Act
        bus.WriteByte(0x400000, 0x35, M68000AccessKind.Write, true);
        bus.WriteByte(0x400004, 0xFA, M68000AccessKind.Write, true);
        bus.WriteByte(0x600001, 0x93, M68000AccessKind.Write, true);
        for (byte mode = 0; mode < 4; mode++)
        {
            bus.WriteByte(0x600003, mode, M68000AccessKind.Write, true);
            results.Add(bus.ReadByte(0x600005, M68000AccessKind.Read, true));
        }

        // Assert
        bus.ReadByte(0x400002, M68000AccessKind.Read, true).Should().Be(0x35);
        bus.ReadByte(0x400006, M68000AccessKind.Read, true).Should().Be(0xFA);
        results.Should().Equal(0x26, 0x49, 0x39, 0xC9);
    }

    [Test]
    public void unlisted_save_ram_should_accept_odd_byte_writes_above_the_rom()
    {
        // Arrange
        var bus = Bus();

        // Act
        bus.WriteByte(0x200013, 0x62, M68000AccessKind.Write, true);

        // Assert
        bus.HasSaveMemory.Should().BeTrue();
        bus.ReadByte(0x200013, M68000AccessKind.Read, true).Should().Be(0x62);
        bus.ReadByte(0x200015, M68000AccessKind.Read, true).Should().Be(0xFF);
    }

    private GenesisBus Bus()
    {
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Words(0x200, 0x60FE);
        return new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;
    }
}
