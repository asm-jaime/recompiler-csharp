using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

internal sealed class InstructionFixture
{
    public List<BusAccess> RunWithIrq(byte[] instruction, int cycle, ushort start = 0x8000, byte status = 0x28)
    {
        byte[] bytes = [.. instruction, 0x4C, (byte)start, (byte)(start >> 8)];
        var cartridge = Cartridge(bytes, start);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bytes.CopyTo(bus.Memory, start);
        var machine = new RecompiledMachine(bus, new CpuState(start, 0xFD, 0x5A, 0, 0, status));
        var trace = new List<BusAccess>();
        machine.BusAccessed += access =>
        {
            trace.Add(access);
            bus.IrqAsserted = access.Cycle >= cycle;
        };
        program.Step(machine);
        program.Step(machine);
        return trace;
    }

    public NromCartridge Cartridge(byte[] program, ushort start = 0x8000)
    {
        var image = new NromImage();
        image.Bytes[0x400C] = (byte)start;
        image.Bytes[0x400D] = (byte)(start >> 8);
        program.CopyTo(image.Bytes, image.ProgramStart + start - 0x8000);
        return NromCartridge.FromINes(image.Bytes);
    }
}
