using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class LaunchTableSplit(NromCartridge cartridge)
{
    private const int PageSize = 16384;

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        ReadOnlySpan<byte> store = [0xA9, 0x8D, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4];
        ReadOnlySpan<byte> jump = [0xA9, 0x4C, 0x9D, 0, 4, 0xB1, 0, 0x9D, 2, 4, 0xC8, 0xB1, 0, 0x9D, 1, 4];
        var builder = program.IndexOf(store);
        if (builder < 0 || program.Slice(builder, Math.Min(48, program.Length - builder)).IndexOf(jump) < 0)
        {
            return [];
        }
        if (program.Length % PageSize != 0 || cartridge.CharacterRom.Length % 8192 != 0)
        {
            throw new InvalidDataException("Expected whole banks for launch records.");
        }
        var menu = program.Slice(builder & ~(PageSize - 1), PageSize);
        var table = Table(menu);
        var indices = Choices(menu);
        if (table < 0 && cartridge.MapperNumber == 200)
        {
            var count = program.Length / PageSize;
            table = CompleteTable(menu, count);
            indices = Enumerable.Range(0, count).ToArray();
        }
        if (table < 0 || indices.Length < 2)
        {
            throw new InvalidDataException("Missing launch records or menu choices.");
        }
        var games = new List<byte[]>();
        var selection = new MappedGame(cartridge);
        foreach (var index in indices)
        {
            var position = table + index * 8;
            if (position + 7 > menu.Length)
            {
                throw new InvalidDataException("Launch record is outside the menu.");
            }
            var record = menu.Slice(position, 7);
            var address = BinaryPrimitives.ReadUInt16BigEndian(record[3..]);
            var entry = BinaryPrimitives.ReadUInt16BigEndian(record[5..]);
            if (address < 0x8000)
            {
                throw new InvalidDataException("Launch record does not select a bank.");
            }
            var mapper = cartridge.MapperNumber switch
            {
                57 when (address & 0xC030) == 0xC030 && record[2] == 0 => new Bmc236(cartridge),
                57 => throw new InvalidDataException("Unrecognized launch record for mapper 57."),
                _ => selection.CreateMapper()
            };
            if (mapper is Bmc236)
            {
                Prepare(mapper, menu, BinaryPrimitives.ReadUInt16BigEndian(record));
            }
            mapper.Write(address, record[2], 1);
            int? target = entry;
            if (entry == 0 && mapper is Bmc236 && (address & 0x30) == 0x30)
            {
                target = null;
            }
            var game = new RamLaunch().Prepare(selection.Extract(mapper, target), menu);
            if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        if (games.Count < 2)
        {
            throw new InvalidDataException("Expected distinct games in the launch table.");
        }
        return games.ToArray();
    }

    private int Table(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 19 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0xA5, var low, 0x69, var first, 0x85, 0, 0xA5, var high, 0x69, var second,
                0x85, 1, 0xA0, 0, 0xA9, 0xA9, 0x8D, 0, 4, ..] && high == low + 1 && second >= 0x80)
            {
                return ((second & 63) << 8) | first;
            }
        }
        return -1;
    }

    private int[] Choices(ReadOnlySpan<byte> menu)
    {
        var choices = new SortedSet<int>();
        for (var offset = 0; offset + 24 <= menu.Length; offset++)
        {
            var first = menu[offset + 1];
            var second = menu[offset + 9];
            var third = menu[offset + 17];
            if (first == second || first == third || second == third ||
                !Choice(menu[offset..]) || !Choice(menu[(offset + 8)..]) || !Choice(menu[(offset + 16)..]))
            {
                continue;
            }
            choices.Add(first);
            choices.Add(second);
            choices.Add(third);
        }
        return choices.ToArray();
    }

    private bool Choice(ReadOnlySpan<byte> row) => row[1] is > 0 and <= 64 && row[2] == 0 && row[3] == row[1];

    private int CompleteTable(ReadOnlySpan<byte> menu, int count)
    {
        if (count is < 3 or > 16 || cartridge.CharacterRom.Length != count * 8192)
        {
            return -1;
        }
        for (var position = 0; position + count * 8 <= menu.Length; position++)
        {
            var seen = 0;
            for (var index = 0; index < count; index++)
            {
                var record = menu[(position + index * 8)..];
                var page = record[5] & 15;
                if (record[0] != index || record[4] < 0x80 || record[6] < 0x80 ||
                    record[4] != menu[position + 4] || page >= count || (seen & (1 << page)) != 0)
                {
                    break;
                }
                seen |= 1 << page;
            }
            if (seen == (1 << count) - 1)
            {
                return position + 1;
            }
        }
        return -1;
    }

    private void Prepare(CartridgeMapper mapper, ReadOnlySpan<byte> menu, ushort routine)
    {
        if (routine < 0x8000)
        {
            throw new InvalidDataException("Missing graphics setup.");
        }
        var offset = routine & 0x3FFF;
        var limit = Math.Min(offset + 16, menu.Length);
        while (offset < limit)
        {
            var code = menu[offset..limit];
            if (code is [0x8D, var low, >= 0x80 and < 0xC0, ..])
            {
                mapper.Write((ushort)((code[2] << 8) | low), 0, 0);
                return;
            }
            offset += code[0] switch
            {
                0x20 or 0x8D => 3,
                0x85 or 0xA9 => 2,
                0xEA => 1,
                _ => throw new InvalidDataException("Unknown graphics setup instruction.")
            };
        }
        throw new InvalidDataException("Missing graphics latch write.");
    }
}
