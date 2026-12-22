using System.Buffers.Binary;

namespace GenesisRecompiler.Runtime.Hardware;

public sealed class GenesisCartridge(byte[] rom)
{
    internal byte[] Bytes { get; } = rom.ToArray();

    internal bool HasPairedRegisterBanks()
    {
        const int tableLength = 4 * sizeof(uint);
        for (var offset = 0x200; offset <= Bytes.Length - tableLength; offset += 2)
        {
            var table = Bytes.AsSpan(offset, tableLength);
            if ((BinaryPrimitives.ReadUInt32BigEndian(table) & 0xFFFE0001) == 0x480000 &&
                (BinaryPrimitives.ReadUInt32BigEndian(table[4..]) & 0xFFFE0001) == 0x4A0000 &&
                (BinaryPrimitives.ReadUInt32BigEndian(table[8..]) & 0xFFFE0001) == 0x4C0000 &&
                (BinaryPrimitives.ReadUInt32BigEndian(table[12..]) & 0xFFFE0001) == 0x4E0000)
            {
                return true;
            }
        }

        return false;
    }
}
