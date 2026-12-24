using FluentAssertions;
using Ps1Recompiler.Runtime;
using Ps1Recompiler.Runtime.Hardware;

namespace Ps1Recompiler.Tests;

public sealed class SerialPortTests
{
    private const uint Data = 0x1F801040;
    private const uint Status = 0x1F801044;
    private const uint Control = 0x1F80104A;

    private byte Send(Ps1Console console, byte value)
    {
        console.Write(Data, value, 1);
        console.Cpu.Cycles += 2000;
        console.AdvanceDevices();
        return (byte)console.Read(Data, 1);
    }

    [Test]
    public void pad_acknowledge_should_end_after_a_short_pulse()
    {
        // Arrange
        var console = new Ps1Console(new byte[Ps1Console.BiosSize], null, "A");
        console.Write(Control, 0x1003, 2);
        console.Write(Data, 1, 1);

        // Act
        console.Cpu.Cycles += 0x88 * 8 + 450 + 10;
        console.AdvanceDevices();
        var during = console.Read(Status, 2) & 0x80;
        console.Cpu.Cycles += 1000;
        var after = console.Read(Status, 2) & 0x80;

        // Assert
        during.Should().Be(0x80);
        after.Should().Be(0);
    }

    [Test]
    public void byte_reads_of_the_pad_port_should_return_only_eight_bits()
    {
        // Arrange
        var console = new Ps1Console(new byte[Ps1Console.BiosSize], null, "A");
        console.Write(Control, 0x1003, 2);
        Send(console, 1);
        console.Write(Data, 0x42, 1);
        console.Cpu.Cycles += 2000;
        console.AdvanceDevices();

        // Act
        var identifier = console.Read(Data, 1);

        // Assert
        identifier.Should().Be(0x41);
    }

    [Test]
    public void pad_should_report_pressed_buttons_as_cleared_bits()
    {
        // Arrange
        var console = new Ps1Console(new byte[Ps1Console.BiosSize], null, "A");
        console.Pad.Pressed = PadButtons.Start | PadButtons.Cross;
        console.Write(Control, 0x1003, 2);

        // Act
        var replies = new[] { Send(console, 1), Send(console, 0x42), Send(console, 0), Send(console, 0), Send(console, 0) };

        // Assert
        replies.Should().Equal(0xFF, 0x41, 0x5A, 0xF7, 0xBF);
    }

    [Test]
    public void memory_card_should_return_a_written_block_and_keep_it()
    {
        // Arrange
        var card = new MemoryCard();
        var block = Enumerable.Range(0, 128).Select(value => (byte)(value * 3)).ToArray();
        var checksum = block.Aggregate((byte)(0x01 ^ 0x23), (sum, value) => (byte)(sum ^ value));
        byte[] write = [0x81, 0x57, 0, 0, 0x01, 0x23, .. block, checksum, 0, 0, 0];
        byte[] read = [0x81, 0x52, 0, 0, 0x01, 0x23, .. new byte[134]];

        // Act
        var written = write.Select(value => card.Exchange(value)).ToArray();
        card.Deselect();
        var returned = read.Select(value => card.Exchange(value)).ToArray();

        // Assert
        written[^1].Should().Be(((byte)0x47, false));
        returned.Skip(10).Take(128).Select(reply => reply.Reply).Should().Equal(block);
        returned[^1].Should().Be(((byte)0x47, false));
        card.Changed.Should().BeTrue();
    }
}
