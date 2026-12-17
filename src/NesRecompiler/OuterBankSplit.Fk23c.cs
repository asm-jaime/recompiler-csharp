namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> FkLaunches(ReadOnlySpan<byte> program)
    {
        var routines = Routines(program);
        if (routines.Count >= 2)
        {
            return routines;
        }
        for (var start = 0; start + 8192 <= program.Length; start += 8192)
        {
            var bank = program.Slice(start, 8192);
            for (var offset = 0; offset + 28 <= bank.Length; offset++)
            {
                var code = bank[offset..];
                List<Launch> launches;
                if (code is [0xA9, _, 0x8D, 0x10 or 0xF0, 0x50, 0xA9, _, 0x8D, _, 0x50,
                    0xA9, _, 0x8D, _, 0x50, 0x6C, 0xFC, 0xFF, ..] &&
                    code[8] == code[3] + 1 && code[13] == code[3] + 2)
                {
                    launches = ParallelRegisters(code);
                }
                else if (code is [0x0A, 0xA8, 0xB9, _, >= 0x80, 0x85, var low, 0xB9, _, >= 0x80, 0x85,
                    var high, 0xA0, 0, 0xB1, var pointer, 0x99, _, < 8, 0xC8, 0xC0, 10, 0xD0, 0xF6, ..] &&
                    low == pointer && high == low + 1 && Word(code[8..]) == Word(code[3..]) + 1)
                {
                    launches = FkPointers(bank, code);
                }
                else if (code is [0xAD, _, < 8, 0x0A, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x8D, _, < 8, 0xB9, _, _,
                    0x8D, _, _, 0xB9, _, _, 0x8D, _, _, ..])
                {
                    launches = RegisterRows(bank, code);
                }
                else
                {
                    continue;
                }
                if (launches.Count >= 2)
                {
                    return launches;
                }
            }
        }
        return [];
    }

    private List<Launch> ParallelRegisters(ReadOnlySpan<byte> code)
    {
        ReadOnlySpan<byte> store = [0xB9, 18, 3, 0x8D, 1, 3, 0xB9, 34, 3, 0x8D, 6, 3, 0xB9, 50, 3, 0x8D, 11, 3];
        var load = code.IndexOf(store);
        if (load < 3 || code[..load] is not [.., 0xA5, _, 0xA8] || code.Length < 66)
        {
            return RamColumns(code);
        }
        for (var offset = 66; offset + 22 <= code.Length; offset++)
        {
            var patch = code[offset..];
            if (patch is not [0xA5, var cursor, 0xC9, < 16, 0xD0, 15, 0xA9, 0x4C, 0x8D, 15, 3,
                0xA9, _, 0x8D, 16, 3, 0xA9, >= 0x80, 0x8D, 17, 3, 0x60, ..] || cursor != code[load - 2])
            {
                continue;
            }
            var games = new List<Launch>();
            for (var index = 0; index < 16 && code[18 + index] != 255; index++)
            {
                int? entry = null;
                if (index == patch[3])
                {
                    entry = patch[12] | (patch[17] << 8);
                }
                games.Add(new Launch([code[18 + index], code[34 + index], code[50 + index]], true, entry));
            }
            if (games.Count > patch[3])
            {
                return games;
            }
        }
        return [];
    }

    private List<Launch> RamColumns(ReadOnlySpan<byte> code)
    {
        for (var index = 18; index + 18 <= code.Length; index++)
        {
            var load = code[index..];
            if (load is not [0x20, _, < 8, 0xA5, var cursor, 0xA8, 0xB9, _, < 8, 0x8D, 6, 3,
                0xB9, _, < 8, 0x8D, 11, 3, ..])
            {
                continue;
            }
            var modeOffset = Word(load[1..]) - 0x300;
            var prg = Word(load[7..]) - 0x300;
            if (modeOffset < 18 || modeOffset >= code.Length || prg < 32 || prg + 32 > code.Length ||
                Word(load[13..]) != 0x300 + prg + 16)
            {
                continue;
            }
            var mode = code[modeOffset..];
            if (mode is not [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA5, _, 0xA8,
                0xB9, _, < 8, 0x8D, 0, 0xA0, 0xB9, _, < 8, 0x8D, 1, 3, 0x60, ..] ||
                mode[9] != cursor || Word(mode[12..]) != 0x300 + prg - 32 ||
                Word(mode[18..]) != 0x300 + prg - 16)
            {
                continue;
            }
            for (var offset = 18; offset < 96 && offset + 3 <= load.Length; offset++)
            {
                if (load[offset] != 0x20)
                {
                    continue;
                }
                var parameters = Word(load[(offset + 1)..]) - 0x300;
                if (parameters < 18 || parameters >= code.Length ||
                    code[parameters..] is not [0xA5, _, 0xC9, _, 0xD0, ..] || code[parameters + 1] != cursor)
                {
                    continue;
                }
                return RamColumnGames(code, prg, parameters + 2);
            }
        }
        return [];
    }

    private List<Launch> RamColumnGames(ReadOnlySpan<byte> code, int prg, int parameters)
    {
        var games = new List<Launch>();
        for (var index = 0; index < 16 && code[prg - 16 + index] != 255; index++)
        {
            int? entry = null;
            var startup = new List<byte>();
            var position = parameters;
            for (var step = 0; step < 32 && position < code.Length; step++)
            {
                var command = code[position..];
                if (command is [0xC9, _, 0xD0, < 128, ..])
                {
                    if (index != command[1])
                    {
                        position += command[3];
                    }
                    position += 4;
                }
                else if (command is [0xA9, 0x4C, 0x8D, 15, 3, 0xA9, _, 0x8D, 16, 3, 0xA9, >= 0x80, 0x8D, 17, 3, ..])
                {
                    entry = command[6] | (command[11] << 8);
                    break;
                }
                else if (command is [0xA9, _, 0x8D, _, < 8, ..])
                {
                    startup.AddRange(command[..5].ToArray());
                    position += 5;
                }
                else if (command is [0xA9, _, 0x85, _, ..])
                {
                    startup.AddRange(command[..4].ToArray());
                    position += 4;
                }
                else if (command is [0x4C, _, < 8, ..] && Word(command[1..]) > position + 0x300)
                {
                    position = Word(command[1..]) - 0x300;
                }
                else
                {
                    break;
                }
            }
            var slot = prg + index;
            games.Add(new Launch([code[slot - 16], code[slot], code[slot + 16]], code[slot - 32] == 0,
                entry, Startup: startup.ToArray()));
        }
        return games;
    }

    private List<Launch> RegisterRows(ReadOnlySpan<byte> bank, ReadOnlySpan<byte> code)
    {
        var source = Word(code[7..]);
        var target = Word(code[10..]);
        if (Word(code[13..]) != source + 1 || Word(code[19..]) != source + 2 ||
            Word(code[16..]) != target + 1 || Word(code[22..]) != target + 2)
        {
            return [];
        }
        for (var offset = 24; offset < 256 && offset + 37 <= code.Length; offset++)
        {
            var transfer = code[offset..];
            if (transfer is not [0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xAD, _, _, 0x8D, 0x10, 0x50,
                0xAD, _, _, 0x8D, 0x11, 0x50, 0xAD, _, _, 0x8D, 0x12, 0x50,
                0xAD, _, _, 0xC9, > 0 and < 16, 0xD0, 3, 0x4C, _, >= 0x80, 0x6C, 0xFC, 0xFF, 0x60, ..] ||
                Word(transfer[6..]) != target || Word(transfer[12..]) != target + 1 ||
                Word(transfer[18..]) != target + 2 || Word(transfer[24..]) != Word(code[1..]))
            {
                continue;
            }
            var direct = transfer[27];
            var table = bank[(source & 8191)..];
            if (table.Length < 4 * (direct + 1))
            {
                return [];
            }
            var games = new List<Launch>();
            for (var index = 0; index < 16 && 4 * index + 4 <= table.Length; index++)
            {
                var row = table.Slice(index * 4, 4);
                if (row[0] != table[0] || row[3] > 1)
                {
                    break;
                }
                int? entry = null;
                if (index == direct)
                {
                    entry = Word(transfer[31..]);
                }
                games.Add(new Launch([.. row[..3], 0x44], row[3] == 0, entry));
            }
            if (games.Count > direct)
            {
                return games;
            }
        }
        return [];
    }

    private List<Launch> FkPointers(ReadOnlySpan<byte> bank, ReadOnlySpan<byte> code)
    {
        var table = Word(code[3..]);
        var pointers = bank[(table & 8191)..];
        var buffer = Word(code[17..]);
        if (pointers.Length < 2)
        {
            return [];
        }
        var length = Word(pointers) - table;
        if (length is < 4 or > 128 || length % 2 != 0 || length >= pointers.Length)
        {
            return [];
        }
        for (var offset = 24; offset < 160 && offset + 31 <= code.Length; offset++)
        {
            var transfer = code[offset..];
            if (transfer is not [0xA9, 0x44, 0x8D, 0xF3, 0x5F, 0xAD, _, _, 0x8D, 0xF0, 0x5F,
                0xAD, _, _, 0x8D, 0xF1, 0x5F, 0xAD, _, _, 0x8D, 0xF2, 0x5F, 0xAD, _, _, 0x8D, 0, 0xA0, ..])
            {
                continue;
            }
            var first = Word(transfer[6..]);
            var prefix = first - buffer;
            if (prefix is not (2 or 3) || Word(transfer[12..]) != first + 1 ||
                Word(transfer[18..]) != first + 2 || Word(transfer[24..]) != first + 3)
            {
                continue;
            }
            return FkRecords(pointers, table, length, prefix);
        }
        return [];
    }

    private List<Launch> FkRecords(ReadOnlySpan<byte> pointers, int table, int length, int prefix)
    {
        var games = new List<Launch>();
        var visited = new HashSet<int>();
        for (var index = 0; index < length; index += 2)
        {
            var offset = Word(pointers[index..]) - table;
            if (!visited.Add(offset))
            {
                continue;
            }
            if (offset < length || offset + prefix + 4 > pointers.Length)
            {
                return [];
            }
            var row = pointers[offset..];
            var registers = row[prefix..];
            if ((registers[0] & 7) > 4 || registers[3] > 1)
            {
                return [];
            }
            if (prefix == 2 && (registers[0] & 7) is 3 or 4 && registers[1] * 16384 >= cartridge.ProgramRom.Length)
            {
                continue;
            }
            int? entry = null;
            if (prefix == 2 && row[1] >= 0x80)
            {
                entry = Word(row);
            }
            else if (prefix == 3 && row is [0x4C, _, >= 0x80, ..])
            {
                entry = Word(row[1..]);
            }
            else if (prefix != 3 || row is not [0x6C, 0xFC, 0xFF, ..])
            {
                return [];
            }
            games.Add(new Launch([.. registers[..3], 0x44], registers[3] == 0, entry));
        }
        return games;
    }
}
