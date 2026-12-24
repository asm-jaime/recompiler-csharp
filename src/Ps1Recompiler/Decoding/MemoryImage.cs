using System.Buffers.Binary;

namespace Ps1Recompiler;

public sealed class MemoryImage(byte[] ram) : ICodeImage
{
    public const uint Start = 0x80010000;
    private const uint Base = 0x80000000;

    public bool Contains(uint address)
    {
        return (address & 3) == 0 && address >= Start && address - Base < ram.Length;
    }

    public uint? ReadWord(uint address)
    {
        if (!Contains(address))
        {
            return null;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan((int)(address - Base)));
    }
}
