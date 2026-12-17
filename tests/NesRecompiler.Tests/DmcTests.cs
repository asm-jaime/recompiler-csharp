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
    public void dmc_last_byte_should_add_one_halt_cycle_when_fetched_just_before_the_output_reload()
    {
        // Arrange
        foreach (var (rate, length, start, expected) in new[]
        {
            (0, 0, 4006, 3), (0, 0, 4007, 4), (0, 0, 4008, 4), (0, 0, 4009, 3),
            (13, 0, 1600, 4), (15, 0, 1390, 4), (0x8F, 0, 1390, 4),
            (0x4F, 0, 1390, 8), (15, 1, 1390, 7)
        })
        {
            var console = Start(0xA5);
            console.Write(0x4010, (byte)rate);
            console.Write(0x4013, (byte)length);
            while (console.Cycles < start - 1)
            {
                console.Read(0);
            }

            // Act
            console.Write(0x4015, 0x1F);
            for (var jump = 0; jump < 6; jump++)
            {
                console.Cpu.JumpAbsolute(0x8100);
            }

            // Assert
            Assert.That(console.Cycles - start - 18, Is.EqualTo(expected),
                $"DMC control {rate:X2}, length {length}, start {start}");
        }
    }

    [Test]
    public void dmc_rate_change_should_use_the_new_period_through_the_reload_cycle()
    {
        // Arrange
        foreach (var write in new[] { 1017, 1018, 1019, 1020 })
        {
            byte[] padding = write switch
            {
                1017 => [0xA5, 0, 0xEA, 0xEA],
                1018 => [0xEA, 0xEA, 0xEA, 0xEA],
                1019 => [0xA5, 0, 0xEA, 0xEA, 0xEA],
                _ => [0xEA, 0xEA, 0xEA, 0xEA, 0xEA]
            };
            var cartridge = new InstructionFixture().Cartridge([
                0xA9, 15, 0x8D, 0x10, 0x40, 0xA9, 1, 0x8D, 0x13, 0x40, 0xA9, 16, 0x8D, 0x15, 0x40,
                0xA2, 195, 0xCA, 0xD0, 0xFD, .. padding,
                0xA9, 13, 0x8D, 0x10, 0x40, 0x85, 2, 0x4C, (byte)(27 + padding.Length), 0x80]);
            var console = DendyConsole.PowerOn(cartridge);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var events = new List<long>();
            console.Cpu.BusAccessed += access =>
            {
                if (console.Cycles > 1000 && access.Address is 0x4010 or 0xC001)
                {
                    events.Add(console.Cycles);
                }
            };

            // Act
            console.RunFrame(program);

            // Assert
            var fetch = write switch { 1020 => 1581, _ => 1611 };
            Assert.That(events, Is.EqualTo(new long[] { write, fetch }), $"Rate write at cycle {write}");
        }
    }

    [Test]
    public void dmc_stop_should_cancel_or_finish_the_refill_according_to_the_write_cycle()
    {
        // Arrange
        foreach (var (stop, resume, fetch) in new[] { (1605, 1608, 0), (1606, 1610, 0), (1607, 1614, 1611), (1608, 1614, 1611) })
        {
            byte[] padding = stop switch
            {
                1605 => [0xA5, 0, 0xEA, 0xEA, 0xEA],
                1606 => [0xEA, 0xEA, 0xEA, 0xEA, 0xEA],
                1607 => [0xA5, 0, 0xEA, 0xEA, 0xEA, 0xEA],
                _ => [0xEA, 0xEA, 0xEA, 0xEA, 0xEA, 0xEA]
            };
            var cartridge = new InstructionFixture().Cartridge([
                0xA9, 13, 0x8D, 0x10, 0x40, 0xA9, 1, 0x8D, 0x13, 0x40, 0xA9, 16, 0x8D, 0x15, 0x40,
                0xA2, 0, 0xCA, 0xD0, 0xFD, 0xA2, 56, 0xCA, 0xD0, 0xFD, .. padding,
                0xA9, 0, 0x8D, 0x15, 0x40, 0x85, 2, 0x4C, (byte)(32 + padding.Length), 0x80]);
            var console = DendyConsole.PowerOn(cartridge);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var events = new List<(long Cycle, ushort Address)>();
            console.Cpu.BusAccessed += access =>
            {
                if (console.Cycles > 1600 && access.Address is 0x4015 or 2 or >= 0xC001)
                {
                    events.Add((console.Cycles, access.Address));
                }
            };
            var expected = new List<(long, ushort)> { (stop, 0x4015) };
            if (fetch != 0)
            {
                expected.Add((fetch, 0xC001));
            }
            expected.Add((resume, 2));

            // Act
            console.RunFrame(program);

            // Assert
            Assert.That(events, Is.EqualTo(expected), $"DMC stop at cycle {stop}");
            Assert.That(console.Read(0x4015) & 16, Is.Zero);
        }
    }

    [Test]
    public void dmc_halt_should_keep_both_controller_shift_registers_until_the_read_resumes()
    {
        // Arrange
        foreach (var port in new byte[] { 0x16, 0x17 })
        {
            var cartridge = new InstructionFixture().Cartridge([
                0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40, 0xA9, 16, 0x8D, 0x15, 0x40,
                0xAD, port, 0x40, 0x85, 2, 0xAD, port, 0x40, 0x85, 3, 0x4C, 25, 0x80]);
            var console = DendyConsole.PowerOn(cartridge);
            console.PlayerOne = 1;
            console.PlayerTwo = 1;
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var reads = new List<(long Cycle, byte Value)>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address == 0x4000 + port && access.Kind == BusAccessKind.Read)
                {
                    reads.Add((console.Cycles, access.Value));
                }
            };

            // Act
            console.RunFrame(program);

            // Assert
            Assert.That(console.Peek(2), Is.EqualTo(0xA1));
            Assert.That(console.Peek(3), Is.EqualTo(0x40));
            Assert.That(reads, Is.EqualTo(new (long, byte)[] { (29, 0x40), (30, 0x40), (32, 0xA1), (39, 0x40) }));
        }
    }

    [Test]
    public void dmc_refills_should_follow_the_dendy_power_on_divider_at_multiple_rates()
    {
        // Arrange
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "dendy-dmc.txt");
        foreach (var row in File.ReadLines(path).Skip(1))
        {
            var trace = row.Split(' ').Select(int.Parse).ToArray();
            var cartridge = new InstructionFixture().Cartridge([
                0xA9, (byte)trace[0], 0x8D, 0x10, 0x40, 0xA9, 1, 0x8D, 0x13, 0x40,
                0xA9, 16, 0x8D, 0x15, 0x40, 0x4C, 15, 0x80]);
            var console = DendyConsole.PowerOn(cartridge);
            var program = new SourceCompiler().Compile(new NesPipeline().CompileGame(cartridge).Source);
            var fetches = new List<(ushort Address, long Cycle)>();
            console.Cpu.BusAccessed += access =>
            {
                if (access.Address is >= 0xC000 and <= 0xC004)
                {
                    fetches.Add((access.Address, console.Cycles));
                }
            };

            // Act
            console.RunFrame(program);

            // Assert
            Assert.That(fetches, Is.EqualTo(trace.Skip(1).Select((cycle, index) =>
                ((ushort)(0xC000 + index), (long)cycle + 1))), $"DMC rate {trace[0]}");
        }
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
