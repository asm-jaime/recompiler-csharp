namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class CartridgeRegisters
{
    private readonly int fixedRegisterCapacity;
    private readonly byte[] wordLatches = new byte[32];
    private byte? first;
    private byte? second;
    private byte? data;
    private byte mode;

    public CartridgeRegisters(byte[] cartridge)
    {
        if (cartridge.Length is 0x100000 or 0x200000 or 0x400000 &&
            cartridge.AsSpan(0x100, 4).SequenceEqual("SEGA"u8) &&
            !cartridge.AsSpan(0x104, 12).ContainsAnyExcept((byte)0, (byte)' ') &&
            !cartridge.AsSpan(0x1A0, 16).ContainsAnyExcept((byte)0))
        {
            fixedRegisterCapacity = cartridge.Length;
        }
    }

    public bool IsWordLatch(uint address)
    {
        return address is 0xA13000 or 0xA13002 or 0xA1303E;
    }

    public void WriteWord(uint address, ushort value)
    {
        wordLatches[(address & 0x3E) >> 1] = (byte)value;
    }

    public ushort ReadWord(uint address)
    {
        if (fixedRegisterCapacity == 0x100000)
        {
            return address switch
            {
                0xA13002 => 1,
                0xA1303E => 0x1F,
                _ => 0x28
            };
        }
        if (fixedRegisterCapacity == 0x200000 && address == 0xA13000)
        {
            return 0x0C;
        }
        return (ushort)(wordLatches[(address & 0x3E) >> 1] >> 1);
    }

    public void Write(uint address, byte value)
    {
        switch (address & 0xFFFFFD)
        {
            case 0x400000:
                first = value;
                return;
            case 0x400004:
                second = value;
                return;
        }

        switch (address & 0xF00007)
        {
            case 0x600001:
                data = value;
                break;
            case 0x600003:
                mode = (byte)(value & 3);
                break;
        }
    }

    public byte? Read(uint address)
    {
        if (fixedRegisterCapacity == 0x400000 && address is 0x400000 or 0x400002)
        {
            return address switch
            {
                0x400000 => 0x63,
                _ => 0x98
            };
        }
        if (fixedRegisterCapacity is 0x200000 or 0x400000 && address is 0x400004 or 0x400006)
        {
            return address switch
            {
                0x400004 => 0xC9,
                _ => 0xF0
            };
        }
        switch (address & 0xFFFFFD)
        {
            case 0x400000:
                return first;
            case 0x400004:
                return second;
        }

        return (address & 0xF00007) switch
        {
            0x600001 => data,
            0x600003 when data.HasValue => mode,
            0x600005 when data is { } value => Transform(value),
            _ => null
        };
    }

    private byte Transform(byte value)
    {
        switch (mode)
        {
            case 0:
                return (byte)(value << 1);
            case 1:
                return (byte)(value >> 1);
            case 2:
                return (byte)((value << 4) | (value >> 4));
            default:
                var result = 0;
                for (var bit = 0; bit < 8; bit++)
                {
                    result = (result << 1) | ((value >> bit) & 1);
                }
                return (byte)result;
        }
    }
}
