namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[][] LetterDirectory(int entry, byte first, byte end, byte key)
    {
        var load = Menu.Slice(entry, Math.Min(96, Menu.Length - entry));
        var offset = load.IndexOf((ReadOnlySpan<byte>)[0xA5, key, 0x0A, 0xAA]);
        if (offset < 3 || load[(offset - 3)..] is not [0x20, _, >= 0x80, ..] ||
            load[offset..] is not [_, _, _, _, 0xBD, _, >= 0x80, 0x8D, 0, var page,
                0xBD, _, _, 0x8D, 1, var high, 0x6C, 0, < 8 and var target, ..] ||
            page != high || target != page || Word(load[(offset + 11)..]) != Word(load[(offset + 5)..]) + 1)
        {
            return [];
        }
        var service = Menu[(Word(load[(offset - 2)..]) & 32767)..];
        if (service is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8 and var destination, 0xE8, 0xE0, >= 14,
                0xD0, 0xF5, 0x60, ..] ||
            Menu[(Word(service[3..]) & 32767)..] is not [0xA0, 0, 0x8C, 0, 0x20, 0x8C, 1, 0x20,
                0x8D, 0, 0x80, 0x6C, 0xFC, 0xFF, ..])
        {
            return [];
        }
        var table = Word(load[(offset + 5)..]) & 32767;
        var choices = Addresses(table, table + (end - first) * 2);
        if (choices.Length != end - first)
        {
            return [];
        }
        var games = new List<byte[]>();
        foreach (var choice in choices)
        {
            var banks = new HashSet<int> { 0 };
            var limit = Math.Min(BankSize, choice + 128);
            foreach (var address in choices)
            {
                if (address > choice && address < limit)
                {
                    limit = address;
                }
            }
            var handler = Menu[choice..limit];
            if (handler is [0xA9, var bank, 0x4C, 0, var transfer, ..] && transfer == destination)
            {
                if (bank == 0 || bank >= Banks)
                {
                    return [];
                }
                banks.Add(bank);
            }
            else
            {
                LetterBanks(handler, banks);
            }
            var code = (ushort)(entry + 32768);
            games.Add(SharedProgram(banks, [0xA9, (byte)(first + games.Count), 0x4C, (byte)code, (byte)(code >> 8)]));
        }
        return games.ToArray();
    }

    private void LetterBanks(ReadOnlySpan<byte> code, HashSet<int> banks)
    {
        DiscoverBanks(code, banks);
        for (var position = 0; position + 3 <= code.Length; position++)
        {
            if (code[position..] is not [0x20 or 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var start = Word(code[(position + 1)..]) & 32767;
            var helper = Menu.Slice(start, Math.Min(96, Menu.Length - start));
            for (var index = 0; index + 9 <= helper.Length; index++)
            {
                if (helper[index..] is [0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, ..])
                {
                    var source = Word(helper[(index + 1)..]) & 32767;
                    DiscoverBanks(Menu.Slice(source, Math.Min(96, Menu.Length - source)), banks);
                    break;
                }
                if (helper[index] == 0x60)
                {
                    break;
                }
            }
        }
    }
}
