using System.Buffers.Binary;

namespace GenesisRecompiler.Runtime.Hardware;

internal sealed class CartridgeBanks
{
    private const int PageBits = 15;
    private const uint PageSize = 1 << PageBits;
    private const uint BootOffset = 0x7E000;
    private readonly uint[] pages = new uint[128];
    private readonly int length;
    private readonly bool fixedBanks;
    private bool booting;
    private int fixedMask;
    private int fixedValue;

    public CartridgeBanks(byte[] rom)
    {
        length = rom.Length;
        for (var index = 0u; index < pages.Length; index++)
        {
            pages[index] = index << PageBits;
        }
        if (length == 0x80000 && rom.AsSpan(0x7E100, 4).SequenceEqual("SEGA"u8))
        {
            var entry = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x7E004));
            fixedBanks = (entry is >= BootOffset and < 0x80000 or >= 0x200 and < 0x2000) && (entry & 1) == 0;
            booting = fixedBanks;
        }
    }

    public Action? Changed { get; set; }

    public uint Translate(uint address)
    {
        if (address >= 0x400000)
        {
            return address;
        }
        if (booting)
        {
            return BootOffset | (address & 0x1FFF);
        }
        return pages[address >> PageBits] | (address & (PageSize - 1));
    }

    public void Write(uint address, byte value)
    {
        if (fixedBanks)
        {
            SelectFixedBanks(address, value);
        }
        else if (length > 0x400000 && address is >= 0xA130F3 and <= 0xA130FF && (address & 1) != 0)
        {
            var first = (address & 14) << 3;
            var start = (uint)(value & 63) << 19;
            if (pages[first] == start)
            {
                return;
            }
            for (var index = 0u; index < 16; index++)
            {
                pages[first + index] = start + (index << PageBits);
            }
            Changed?.Invoke();
        }
        else if (length == 0x200000 && address is >= 0x700000 and < 0x800000)
        {
            if (pages[0] == (uint)(value & 63) << PageBits)
            {
                return;
            }
            for (var index = 0u; index < 32; index++)
            {
                pages[index] = (index | (uint)(value & 63)) << PageBits;
            }
            Changed?.Invoke();
        }
    }

    private void SelectFixedBanks(uint address, byte value)
    {
        if (!booting)
        {
            return;
        }
        switch (address)
        {
            case 0x402000:
                fixedMask = (value & 3) << 2;
                break;
            case 0x404000:
                fixedValue = (value & 3) << 2;
                break;
            case 0x400000 when (value & 1) != 0:
                booting = false;
                for (var index = 0; index < pages.Length; index++)
                {
                    var page = (index & ~fixedMask) | (fixedValue & fixedMask);
                    pages[index] = (uint)(page & 15) << PageBits;
                }
                Changed?.Invoke();
                break;
        }
    }
}
