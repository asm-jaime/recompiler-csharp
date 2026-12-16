using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class DmcTests
{
    private DendyConsole Start(byte sample)
    {
        var image = new NromImage(2);
        new byte[] { 0x4C, 0, 0x81 }.CopyTo(image.Bytes, 16 + 256);
        image.Bytes[16 + 0x4000] = sample;
        image.Bytes[16 + 0x7FFD] = 0x81;
        var console = DendyConsole.PowerOn(NromCartridge.FromINes(image.Bytes));
        console.Write(0x4017, 0x40);
        console.Write(0x4010, 0x8F);
        console.Write(0x4011, 64);
        console.Write(0x4012, 0);
        console.Write(0x4013, 0);
        return console;
    }

    [Test]
    public void dmc_should_steal_three_cycles_and_latch_irq_at_last_sample_fetch()
    {
        // Arrange
        var console = Start(0xA5);
        var reads = new List<BusAccess>();
        console.Cpu.BusAccessed += reads.Add;

        // Act
        console.Write(0x4015, 16);
        console.Cpu.JumpAbsolute(0x8100);
        console.Cpu.JumpAbsolute(0x8100);
        var first = console.Read(0x4015);
        var second = console.Read(0x4015);
        console.Write(0x4015, 0);

        // Assert
        Assert.That(reads, Has.Count.EqualTo(9));
        Assert.That(reads.Single(read => read.Address == 0xC000).Value, Is.EqualTo(0xA5));
        Assert.That(first, Is.EqualTo(128));
        Assert.That(second, Is.EqualTo(128));
        Assert.That(console.IrqAsserted, Is.False);
    }

    [Test]
    public void dmc_should_wrap_samples_to_8000_and_stop_after_the_requested_length()
    {
        // Arrange
        var console = Start(0);
        console.Write(0x4012, 255);
        console.Write(0x4013, 4);
        var addresses = new List<int>();
        console.Cpu.BusAccessed += access =>
        {
            if (access.Address >= 0xFFC0)
            {
                addresses.Add(access.Address);
            }
            if (access.Address == 0x8000)
            {
                addresses.Add(access.Address);
            }
        };

        // Act
        console.Write(0x4015, 16);
        for (var step = 0; step < 11000; step++)
        {
            console.Cpu.JumpAbsolute(0x8100);
        }

        // Assert
        Assert.That(addresses, Is.EqualTo(Enumerable.Range(0xFFC0, 64).Append(0x8000)));
        Assert.That(console.Read(0x4015), Is.EqualTo(128));
    }

    [Test]
    public void dmc_should_mix_opposite_deltas_and_repeat_without_interrupt()
    {
        // Arrange
        var high = Start(255);
        var low = Start(0);

        // Act
        foreach (var console in new[] { high, low })
        {
            console.Write(0x4010, 0xCF);
            console.Write(0x4015, 16);
            for (var step = 0; step < 2000; step++)
            {
                console.Cpu.JumpAbsolute(0x8100);
            }
        }

        // Assert
        Assert.That(high.Samples[^1], Is.GreaterThan(low.Samples[^1]));
        Assert.That(high.Read(0x4015), Is.EqualTo(16));
        Assert.That(high.IrqAsserted, Is.False);
    }
}
