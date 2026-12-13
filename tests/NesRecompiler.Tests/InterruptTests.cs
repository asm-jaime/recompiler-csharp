using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

public sealed class InterruptTests
{
    [Test]
    public void sei_should_allow_an_irq_asserted_during_its_opcode_fetch_and_push_i_set()
    {
        // Arrange
        var (program, machine, trace) = CreateRun(irqCycle: 1);

        // Act
        program.Step(machine);
        program.Step(machine);
        program.Step(machine);

        // Assert
        Assert.That(trace, Is.EqualTo(new[]
        {
            new BusAccess(1, BusAccessKind.Read, 0x8000, 0x78),
            new BusAccess(2, BusAccessKind.Read, 0x8001, 0x4C),
            new BusAccess(3, BusAccessKind.Read, 0x8001, 0x4C),
            new BusAccess(4, BusAccessKind.Read, 0x8001, 0x4C),
            new BusAccess(5, BusAccessKind.Write, 0x01FD, 0x80),
            new BusAccess(6, BusAccessKind.Write, 0x01FC, 0x01),
            new BusAccess(7, BusAccessKind.Write, 0x01FB, 0x24),
            new BusAccess(8, BusAccessKind.Read, 0xFFFE, 0x00),
            new BusAccess(9, BusAccessKind.Read, 0xFFFF, 0xC0),
            new BusAccess(10, BusAccessKind.Read, 0xC000, 0xA9),
            new BusAccess(11, BusAccessKind.Read, 0xC001, 0x42)
        }));
        Assert.That(machine.State.StackPointer, Is.EqualTo(0xFA));
        Assert.That(machine.Accumulator, Is.EqualTo(0x42));
    }

    [Test]
    public void sei_should_mask_an_irq_asserted_one_cycle_later()
    {
        // Arrange
        var (program, machine, trace) = CreateRun(irqCycle: 2);

        // Act
        while (machine.Cycles < 100)
        {
            program.Step(machine);
        }

        // Assert
        Assert.That(trace.Any(access => access.Address is 0xFFFE or 0xFFFF), Is.False);
        Assert.That(machine.State.StackPointer, Is.EqualTo(0xFD));
        Assert.That(machine.Accumulator, Is.EqualTo(0x42));
    }

    private (IRecompiledProgram Program, RecompiledMachine Machine, List<BusAccess> Trace) CreateRun(int irqCycle)
    {
        var image = new NromImage(2);
        image.Bytes[0x800D] = 0x80;
        image.Bytes[0x800F] = 0xC0;
        byte[] entry = [0x78, 0x4C, 0x00, 0xC0];
        byte[] handler = [0xA9, 0x42, 0x4C, 0x00, 0xC0];
        entry.CopyTo(image.Bytes, image.ProgramStart);
        handler.CopyTo(image.Bytes, image.ProgramStart + 0x4000);
        var cartridge = NromCartridge.FromINes(image.Bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        Array.Copy(image.Bytes, image.ProgramStart, bus.Memory, 0x8000, 32768);
        var machine = new RecompiledMachine(bus, new CpuState(0x8000, 0xFD, 0, 0, 0, 0x20));
        var trace = new List<BusAccess>();
        machine.BusAccessed += access =>
        {
            trace.Add(access);
            bus.IrqAsserted = access.Cycle >= irqCycle;
        };
        return (program, machine, trace);
    }
}
