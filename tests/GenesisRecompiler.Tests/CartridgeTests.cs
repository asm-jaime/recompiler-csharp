using FluentAssertions;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class CartridgeTests
{
    [Test]
    public void cd_boot_rom_should_bank_program_ram_while_the_main_processor_owns_the_bus()
    {
        // Arrange
        var rom = new HandAssembledRom(0x20000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x180, 0x42522030)
            .Words(0x200, 0x60FE);
        var bus = new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;

        // Act
        bus.WriteByte(0xA12001, 0, M68000AccessKind.Write, true);
        var reset = bus.ReadByte(0xA12001, M68000AccessKind.Read, true);
        bus.WriteWord(0x20000, 0x1234, M68000AccessKind.Write, true);
        bus.WriteWord(0xA12002, 0x00C0, M68000AccessKind.Write, true);
        bus.WriteWord(0x20000, 0x5678, M68000AccessKind.Write, true);
        var last = bus.ReadWord(0x20000, M68000AccessKind.Read, true);
        bus.WriteByte(0xA12003, 0, M68000AccessKind.Write, true);
        bus.WriteByte(0xA12001, 1, M68000AccessKind.Write, true);
        bus.WriteWord(0x20000, 0xABCD, M68000AccessKind.Write, true);
        bus.WriteByte(0xA12001, 3, M68000AccessKind.Write, true);

        // Assert
        reset.Should().Be(2);
        last.Should().Be(0x5678);
        bus.ReadByte(0xA12001, M68000AccessKind.Read, true).Should().Be(3);
        bus.ReadWord(0x20000, M68000AccessKind.Read, true).Should().Be(0x1234);
    }

    [Test]
    public void z80_bank_should_read_the_same_fixed_cartridge_registers_as_the_main_cpu()
    {
        // Arrange
        var rom = new HandAssembledRom(0x200000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x100, 0x53454741)
            .Words(0x200, 0x60FE);
        rom.Bytes.AsSpan(0x104, 0xFC).Fill(0xFF);
        var bus = new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;

        // Act
        for (var bit = 15; bit < 24; bit++)
        {
            bus.WriteMemory(0x6000, (byte)((0x400000 >> bit) & 1));
        }

        // Assert
        bus.ReadMemory(0x8000).Should().Be(0x63);
        bus.ReadMemory(0x8002).Should().Be(0x98);
        bus.ReadMemory(0x8004).Should().Be(0xC9);
        bus.ReadMemory(0x8006).Should().Be(0x18);
        bus.ReadByte(0x400006, M68000AccessKind.Read, true).Should().Be(0x18);
    }

    [Test]
    public void fixed_cartridge_ports_should_ignore_word_writes_on_boards_without_address_ranges()
    {
        // Arrange
        var small = RegisterBus(0x100000);
        var medium = RegisterBus(0x200000);
        var standard = RegisterBus(0x100000, 0xFFFFF);

        // Act
        foreach (var bus in new[] { small, medium, standard })
        {
            bus.WriteWord(0xA13000, 0x0056, M68000AccessKind.Write, true);
        }

        // Assert
        small.ReadWord(0xA13000, M68000AccessKind.Read, true).Should().Be(0x28);
        small.ReadWord(0xA13002, M68000AccessKind.Read, true).Should().Be(1);
        small.ReadWord(0xA1303E, M68000AccessKind.Read, true).Should().Be(0x1F);
        medium.ReadWord(0xA13000, M68000AccessKind.Read, true).Should().Be(0x0C);
        standard.ReadWord(0xA13000, M68000AccessKind.Read, true).Should().Be(0x2B);
    }

    [Test]
    public void fixed_byte_registers_should_decode_each_even_address_independently()
    {
        // Arrange
        var bus = RegisterBus(0x400000);

        // Act
        bus.WriteByte(0x400000, 0xBB, M68000AccessKind.Write, true);
        bus.WriteByte(0x400004, 0xAA, M68000AccessKind.Write, true);

        // Assert
        bus.ReadByte(0x400000, M68000AccessKind.Read, true).Should().Be(0x63);
        bus.ReadByte(0x400002, M68000AccessKind.Read, true).Should().Be(0x98);
        bus.ReadByte(0x400004, M68000AccessKind.Read, true).Should().Be(0xC9);
        bus.ReadByte(0x400006, M68000AccessKind.Read, true).Should().Be(0xF0);
    }

    private GenesisBus RegisterBus(int capacity, uint declaredEnd = 0)
    {
        var rom = new HandAssembledRom(capacity)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x100, 0x53454741)
            .Long(0x1A4, declaredEnd)
            .Words(0x200, 0x60FE);
        return new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;
    }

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

    [Test]
    public void save_ram_behind_a_large_rom_should_follow_the_cartridge_switch()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400000)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x1B0, 0x5241F820)
            .Long(0x1B4, 0x200001)
            .Long(0x1B8, 0x20FFFF)
            .Words(0x200, 0x60FE)
            .Words(0x20FFF0, 0x1274);
        var bus = new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;

        // Act
        bus.WriteByte(0x20FFF1, 0x11, M68000AccessKind.Write, true);
        var hidden = bus.ReadByte(0x20FFF1, M68000AccessKind.Read, true);
        bus.WriteByte(0xA130F1, 1, M68000AccessKind.Write, true);
        var untouched = bus.ReadByte(0x20FFF1, M68000AccessKind.Read, true);
        bus.WriteByte(0x20FFF1, 0xAE, M68000AccessKind.Write, true);
        bus.WriteByte(0xA130F1, 3, M68000AccessKind.Write, true);
        bus.WriteByte(0x20FFF1, 0x55, M68000AccessKind.Write, true);
        var protectedValue = bus.ReadByte(0x20FFF1, M68000AccessKind.Read, true);
        bus.WriteByte(0xA130F1, 0, M68000AccessKind.Write, true);
        var restored = bus.ReadByte(0x20FFF1, M68000AccessKind.Read, true);

        // Assert
        hidden.Should().Be(0x74);
        untouched.Should().Be(0);
        protectedValue.Should().Be(0xAE);
        restored.Should().Be(0x74);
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
