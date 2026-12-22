namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class CartridgeRegisters
{
    private readonly byte?[] fixedBytes = new byte?[4];
    private readonly byte? fixedWord;
    private readonly byte[] wordLatches = new byte[32];
    private byte? first;
    private byte? second;
    private byte? data;
    private byte mode;

    public CartridgeRegisters(byte[] cartridge)
    {
        if (cartridge.Length < 0x1B0 || !cartridge.AsSpan(0x100, 4).SequenceEqual("SEGA"u8))
        {
            return;
        }

        var padding = cartridge.AsSpan(0x104, 12);
        var ranges = cartridge.AsSpan(0x1A0, 16);
        if (!padding.ContainsAnyExcept((byte)0, (byte)' ') && !ranges.ContainsAnyExcept((byte)0))
        {
            switch (cartridge.Length)
            {
                case 0x100000:
                    fixedWord = 0x28;
                    break;
                case 0x200000:
                    fixedWord = 0x0C;
                    fixedBytes = [null, null, 0xC9, 0xF0];
                    break;
                case 0x400000:
                    fixedBytes = [0x63, 0x98, 0xC9, 0xF0];
                    break;
            }
        }
        else if (cartridge.Length == 0x200000 && !padding.ContainsAnyExcept((byte)0xFF) &&
                 !ranges.ContainsAnyExcept((byte)0xFF))
        {
            fixedBytes = [0x63, 0x98, 0xC9, 0x18];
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
        if (address == 0xA13000 && fixedWord is { } value)
        {
            return value;
        }
        if (fixedWord == 0x28)
        {
            return address switch
            {
                0xA13002 => 1,
                _ => 0x1F
            };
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
        if ((address & 0xFFFFF9) == 0x400000 && fixedBytes[(address & 6) >> 1] is { } fixedValue)
        {
            return fixedValue;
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
