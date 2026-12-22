using FluentAssertions;
using GenesisRecompiler.Runtime.Hardware;
using GenesisRecompiler.Tests.Programs;

namespace GenesisRecompiler.Tests;

public sealed class SerialSaveTests
{
    private const uint Port = 0x200001;

    [Test]
    public void serial_save_port_should_acknowledge_and_wrap_writes_within_the_page()
    {
        // Arrange
        var rom = new HandAssembledRom(0x400)
            .Long(0, 0xFFFE00)
            .Long(4, 0x200)
            .Long(0x1B0, 0x5241E840)
            .Long(0x1B4, Port)
            .Long(0x1B8, Port)
            .Words(0x200, 0x60FE);
        var bus = new ConsoleProgram().RunFrames(rom.Bytes, 1).Bus;

        // Act
        Start(bus);
        var acknowledgements = new[] { Send(bus, 0x0E), Send(bus, 0xA3), Send(bus, 0x5C) };
        Stop(bus);
        Start(bus);
        var readAddress = Send(bus, 0x0D);
        var first = Receive(bus, 0);
        var second = Receive(bus, 1);
        Stop(bus);

        // Assert
        acknowledgements.Should().Equal(0, 0, 0);
        readAddress.Should().Be(0);
        bus.Sram[4].Should().Be(0x5C);
        bus.Sram[7].Should().Be(0xA3);
        first.Should().Be(0xFF);
        second.Should().Be(0xA3);
    }

    private void Start(GenesisBus bus)
    {
        Drive(bus, 3, 2, 0);
    }

    private void Stop(GenesisBus bus)
    {
        Drive(bus, 0, 2, 3);
    }

    private void Drive(GenesisBus bus, params byte[] states)
    {
        foreach (var state in states)
        {
            bus.WriteByte(Port, state, M68000AccessKind.Write, true);
        }
    }

    private int Clock(GenesisBus bus, byte data)
    {
        Drive(bus, data, (byte)(data | 2));
        var bit = bus.ReadByte(Port, M68000AccessKind.Read, true) & 1;
        Drive(bus, data);
        return bit;
    }

    private int Send(GenesisBus bus, byte value)
    {
        for (var bit = 7; bit >= 0; bit--)
        {
            Clock(bus, (byte)((value >> bit) & 1));
        }
        return Clock(bus, 1);
    }

    private int Receive(GenesisBus bus, byte acknowledge)
    {
        var value = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            value = (value << 1) | Clock(bus, 1);
        }
        Clock(bus, acknowledge);
        return value;
    }
}
