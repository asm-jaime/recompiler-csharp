namespace NesRecompiler.Runtime;

internal sealed class NromBus(NromCartridge cartridge) : ICpuBus
{
    private readonly byte[] ram = new byte[2048];

    public string ImageSha256 => cartridge.ImageSha256;
    public bool IrqAsserted => false;
    public int ProgramOffset(ushort address) => cartridge.ProgramOffset(address);
    public byte Read(ushort address) => Peek(address);

    public byte Peek(ushort address) => address switch
    {
        < 0x2000 => ram[address & 0x07FF],
        >= 0x8000 => cartridge.Read(address),
        _ => throw new NotSupportedException($"Unsupported NROM read at CPU ${address:X4}.")
    };

    public void Write(ushort address, byte value)
    {
        if (address >= 0x2000)
        {
            throw new NotSupportedException($"Unsupported NROM write at CPU ${address:X4}.");
        }
        ram[address & 0x07FF] = value;
    }
}
