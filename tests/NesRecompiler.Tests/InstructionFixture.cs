using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

internal sealed class InstructionFixture
{
    public List<BusAccess> RunWithIrq(byte[] instruction, int cycle)
    {
        byte[] bytes = [.. instruction, 0x4C, 0, 0x80];
        var cartridge = Cartridge(bytes);
        var program = new SourceCompiler().Compile(new NesPipeline().Compile(cartridge).Source);
        var bus = new FlatBus { ImageSha256 = cartridge.ImageSha256, Map = cartridge.ProgramOffset };
        bytes.CopyTo(bus.Memory, 0x8000);
        var machine = new RecompiledMachine(bus, new CpuState(0x8000, 0xFD, 0x5A, 0, 0, 0x28));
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

    public NromCartridge Cartridge(byte[] program)
    {
        var image = new NromImage();
        image.Bytes[0x400D] = 0x80;
        program.CopyTo(image.Bytes, image.ProgramStart);
        return NromCartridge.FromINes(image.Bytes);
    }
}
