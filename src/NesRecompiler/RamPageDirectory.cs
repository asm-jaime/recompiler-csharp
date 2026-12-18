using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class RamPageDirectory
{
    public bool HasLookup(ReadOnlySpan<byte> ram, byte table)
    {
        ReadOnlySpan<byte> lookup = [0xA5, 0x33, 0x0A, 0xA8, 0xB9, table, 3, 0x85, 1, 0xC8, 0xB9, table, 3,
            0x85, 0, 0xA0, 0, 0xB1, 0, 0x99, 0, 3, 0xC8, 0xC0, 20, 0x90, 0xF6];
        return ram.IndexOf(lookup) >= 0;
    }

    public int Count(ReadOnlySpan<byte> ram)
    {
        if (!HasLookup(ram, 0xDC))
        {
            return 0;
        }
        for (var index = 0; index + 15 <= ram.Length; index++)
        {
            if (ram[index..] is [0x0A, 0x0A, 0x18, 0x69, 4, 0xA8, 0xB9, _, _, 0x95, 0x3B, 0xCA, 0x88,
                0xD0, 0xF7, ..])
            {
                var table = BinaryPrimitives.ReadUInt16LittleEndian(ram[(index + 7)..]) - 0x300;
                if (table >= 0 && table + 2 < ram.Length && ram[table + 2] <= 18 &&
                    ram[table + 2] == ram[table + 1] + 1)
                {
                    return ram[table + 2];
                }
            }
        }
        return 0;
    }
}
