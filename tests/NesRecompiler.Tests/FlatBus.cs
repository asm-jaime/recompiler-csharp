using NesRecompiler.Runtime;

namespace NesRecompiler.Tests;

internal sealed class FlatBus : ICpuBus
{
    public byte[] Memory { get; } = new byte[65536];
    public string ImageSha256 { get; init; } = "";
    public Func<ushort, int> Map { get; init; } = address => address;
    public bool IrqAsserted { get; set; }

    public int ProgramOffset(ushort address) => Map(address);
    public byte Read(ushort address) => Memory[address];
    public void Write(ushort address, byte value) => Memory[address] = value;
    public byte Peek(ushort address) => Memory[address];
}
