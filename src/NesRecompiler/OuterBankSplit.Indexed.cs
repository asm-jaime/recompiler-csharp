namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> IndexedTables(ReadOnlySpan<byte> program)
    {
        for (var start = 0; start + 16384 <= program.Length; start += 16384)
        {
            var menu = program.Slice(start, 16384);
            for (var index = 0; index + 44 <= menu.Length; index++)
            {
                var lookup = menu[index..];
                if (lookup is [0xA2, 0, 0xA4, _, 0xB1, 0, 0xC9, 0x20, 0xB0, _, 0x0A, 0x0A, 0x0A, 0xA8,
                    0xB9, _, >= 0x80, 0x9D, var low, < 8, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x60, ..])
                {
                    var launches = PagedRows(menu, Word(lookup[15..]) & 16383, low, lookup[19]);
                    if (launches.Count >= 2)
                    {
                        return launches;
                    }
                }
                if (lookup is [0xA9, _, 0x18, 0x6D, _, _, 0x85, var pointer, 0xA9, >= 0x80, 0x6D, _, _, 0x85, _,
                    0xA0, 2, 0xB1, _, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x85, _, 0xB9, _, _, 0x85, _,
                    0xA0, 0, 0xB1, _, 0x99, _, < 8, 0xC8, 0xC0, 10, 0xD0, 0xF6, ..] &&
                    lookup[18] == pointer && lookup[25] == pointer && lookup[34] == pointer &&
                    Word(lookup[27..]) == Word(lookup[22..]) + 1)
                {
                    var launches = IndexedRows(menu, lookup);
                    if (launches.Count >= 2)
                    {
                        return launches;
                    }
                }
                if (lookup is [0xA5, _, 0x0A, 0x85, var temp, 0x0A, 0x18, 0x65, _, 0x85, _,
                    0xA5, _, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x18, 0x65, _, 0x85, _, 0xB9, _, _, 0x69, 0,
                    0x85, _, 0xA0, 0, 0xB1, _, 0x99, _, 0, 0xC8, 0xC0, 6, 0x90, 0xF6, ..] &&
                    lookup[8] == temp && lookup[10] == temp && lookup[20] == temp && lookup[22] == lookup[33] &&
                    Word(lookup[24..]) == Word(lookup[16..]) + 1)
                {
                    var launches = SetupRows(menu, Word(lookup[16..]) & 16383, lookup[35]);
                    if (launches.Count >= 2)
                    {
                        return launches;
                    }
                }
            }
        }
        return [];
    }

    private List<Launch> PagedRows(ReadOnlySpan<byte> menu, int offset, byte low, byte page)
    {
        var ram = cartridge.CharacterRom.IsEmpty;
        if (ram)
        {
            ReadOnlySpan<byte> copy = [0xA2, 4, 0xBD, (byte)(low + 3), page, 0x9D];
            var start = menu.IndexOf(copy);
            if (start < 0 || start + 8 > menu.Length)
            {
                return [];
            }
            ReadOnlySpan<byte> store = [0xBD, menu[start + 6], menu[start + 7], 0x8D, 0, 0x60,
                0xE8, 0xE0, 4, 0xD0, 0xF5];
            if (menu.IndexOf(store) < 0)
            {
                return [];
            }
        }
        else if (!HasTransfer(menu, (byte)(low + 3), page))
        {
            return [];
        }
        var launches = new List<Launch>();
        for (byte slot = 0; slot < 32 && offset + 8 <= menu.Length; slot++, offset += 8)
        {
            var row = menu.Slice(offset, 8);
            if (row[7] != slot || row[6] is not (0xFE or 0xFC or 0xBE) || row[5] != 10)
            {
                break;
            }
            var registers = row.Slice(3, 4).ToArray();
            if (ram)
            {
                if (row[1] != 0 || row[2] != 0x80)
                {
                    break;
                }
                var graphics = (row[0] & 127) % (cartridge.ProgramRom.Length / 8192);
                launches.Add(new Launch(registers, row[0] < 128, null, PatternPage: graphics));
            }
            else
            {
                if (row[1] >= 8 || row[2] > 1)
                {
                    break;
                }
                launches.Add(new Launch(registers, row[2] == 0, null, Startup: [0xA9, slot, 0x8D, row[0], row[1]]));
            }
        }
        return launches;
    }

    private bool HasTransfer(ReadOnlySpan<byte> menu, byte low, byte high)
    {
        ReadOnlySpan<byte> transfer =
        [
            0xAD, low, high, 0x8D, 0, 0x60, 0xAD, (byte)(low + 1), high, 0x8D, 0, 0x60,
            0xAD, (byte)(low + 2), high, 0x8D, 0, 0x60, 0xAD, (byte)(low + 3), high, 0x8D, 0, 0x60
        ];
        return menu.IndexOf(transfer) >= 0;
    }

    private List<Launch> IndexedRows(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        var order = ((code[9] << 8) | code[1]) & 16383;
        var table = Word(code[22..]) & 16383;
        if (!HasTransfer(menu, code[36], code[37]) || table + 2 > menu.Length)
        {
            return [];
        }
        var length = (Word(menu[table..]) & 16383) - table;
        if (length is < 4 or > 256 || length % 2 != 0 || order + length * 2 > menu.Length)
        {
            return [];
        }
        var launches = new List<Launch>();
        var seen = new HashSet<int>();
        for (var index = 0; index < length / 2; index++)
        {
            var number = menu[order + index * 4 + 2];
            if (number >= length / 2 || !seen.Add(number))
            {
                return [];
            }
            var start = Word(menu[(table + number * 2)..]) & 16383;
            if (start < table + length || start + 8 > menu.Length)
            {
                return [];
            }
            var row = menu[start..];
            if (row[3] is not (0xFC or 0xFE) || row[4] > 1)
            {
                return [];
            }
            var init = ParameterStores(menu, code[36], code[37], row[7]);
            launches.Add(new Launch(row[..4].ToArray(), row[4] == 0, null, Startup: init));
        }
        return launches;
    }

    private byte[] ParameterStores(ReadOnlySpan<byte> menu, byte low, byte high, byte parameter)
    {
        ReadOnlySpan<byte> setup = [0xAD, (byte)(low + 4), high, 0x8D, 0, 0xA0, 0xAD, (byte)(low + 7), high];
        var start = menu.IndexOf(setup);
        if (start < 0 || parameter == 0)
        {
            return [];
        }
        var init = new List<byte> { 0xA9, parameter };
        var code = menu[(start + setup.Length)..];
        for (var index = 0; index < 16; index++)
        {
            var length = code switch
            {
                [0x8D, _, < 8, ..] => 3,
                [0x85, _, ..] => 2,
                [0xAD, var source, var page, ..] when source == low + 7 && page == high => 3,
                _ => 0
            };
            if (length == 0)
            {
                break;
            }
            if (code[0] != 0xAD)
            {
                init.AddRange(code[..length]);
            }
            code = code[length..];
        }
        return init.ToArray();
    }

    private List<Launch> SetupRows(ReadOnlySpan<byte> menu, int directory, byte buffer)
    {
        ReadOnlySpan<byte> transfer = [0xA0, 0, 0xB9, buffer, 0, 0x8D, 0, 0x60, 0xC8, 0xC0, 4, 0x90, 0xF5,
            0x6C, 0xFC, 0xFF];
        var copy = menu.IndexOf(transfer);
        if (copy < 10 || directory + 2 > menu.Length ||
            menu[(copy - 10)..] is not [0xA5, var low, 0x8D, _, < 8, 0xA5, var high, 0x8D, _, < 8, ..] ||
            low != buffer + 4 || high != buffer + 5)
        {
            return [];
        }
        var table = menu[(copy - 10)..];
        var size = (Word(menu[directory..]) & 16383) - directory;
        if (size is < 4 or > 64 || size % 2 != 0)
        {
            return [];
        }
        var starts = new SortedSet<int>();
        for (var index = 0; index < size; index += 2)
        {
            var location = Word(menu[(directory + index)..]) & 16383;
            if (location < directory + size || location >= copy)
            {
                return [];
            }
            starts.Add(location);
        }
        var options = new List<Launch>();
        foreach (var first in starts)
        {
            var selections = new List<Launch>();
            for (var position = first; position + 6 <= copy && selections.Count < 64; position += 6)
            {
                var row = menu[position..];
                if (position != first && starts.Contains(position) || row[3] is not (0xF0 or 0xE0))
                {
                    break;
                }
                byte[] init = [0xA9, row[4], 0x8D, table[3], table[4], 0xA9, row[5], 0x8D, table[8], table[9]];
                selections.Add(new Launch(row[..4].ToArray(), true, null, Startup: init));
            }
            if (selections.Count > options.Count)
            {
                options = selections;
            }
        }
        return options;
    }
}
