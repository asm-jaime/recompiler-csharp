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
    public bool IsProgramRom(ushort address) => address >= 0x8000 && Mapper?.MapsProgram(address) != false ||
        (address is >= 0x4020 and < 0x8000 && Mapper?.LowProgramOffset(address) is not null);
    public int ProgramOffset(ushort address) => address switch
    {
        >= 0x4020 and < 0x8000 when Mapper?.LowProgramOffset(address) is int offset => offset,
        >= 0x8000 when Mapper is not null => Mapper.ProgramOffset(address),
        _ => cartridge.ProgramOffset(address)
    };
    public byte Read(ushort address)
    {
        cycles++;
        if (address >= 0x8000)
        {
            Mapper?.BeforeProgramRead(address);
        }
        var value = Peek(address);
        if (address >= 0x8000)
        {
            Mapper?.ProgramRead(address, value);
        }
        return value;
    }

    public byte Peek(ushort address) => address switch
    {
        < 0x2000 => ram[address & 0x07FF],
        _ when IsProgramRom(address) => cartridge.ProgramRom.Span[ProgramOffset(address)],
        >= 0x8000 when Mapper is not null => Mapper.ReadHigh(address, 0),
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
