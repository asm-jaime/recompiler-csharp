namespace NesRecompiler.Runtime;

internal sealed class NromBus(NromCartridge cartridge) : ICpuBus
{
    private readonly byte[] ram = new byte[2048];
    internal Span<byte> WorkRam => ram;

    private long cycles;
    public CartridgeMapper? Mapper { get; } = CartridgeMapper.Create(cartridge);
    public int MapperNumber => cartridge.MapperNumber;

    public string ImageSha256 => cartridge.ImageSha256;
    public bool IrqAsserted => false;
    public int ProgramOffset(ushort address) => address switch
    {
        >= 0x8000 when Mapper is not null => Mapper.ProgramOffset(address),
        _ => cartridge.ProgramOffset(address)
    };
    public byte Read(ushort address)
    {
        cycles++;
        return Peek(address);
    }

    public byte Peek(ushort address) => address switch
    {
        < 0x2000 => ram[address & 0x07FF],
        >= 0x8000 => cartridge.ProgramRom.Span[ProgramOffset(address)],
        _ => throw new NotSupportedException($"Unsupported NROM read at CPU ${address:X4}.")
    };

    public void Write(ushort address, byte value) => Write(address, value, ++cycles);

    public void Write(ushort address, byte value, long cycle)
    {
        if (address >= 0x8000 && Mapper is not null)
        {
            Mapper.Write(address, value, cycle);
            return;
        }
        if (address >= 0x2000)
        {
            throw new NotSupportedException($"Unsupported NROM write at CPU ${address:X4}.");
        }
        ram[address & 0x07FF] = value;
    }
}
