namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> PatternLauncher(ReadOnlySpan<byte> program, ReadOnlySpan<byte> patterns)
    {
        if (cartridge.ResetVector < 0x8000)
        {
            return [];
        }
        var start = cartridge.ProgramOffset(cartridge.ResetVector);
        var reset = program.Slice(start, Math.Min(256, program.Length - start));
        for (var offset = 0; offset + 42 <= reset.Length; offset++)
        {
            if (reset[offset..] is not [0xA0, 0, 0xA9, 0, 0x85, var low, 0xA9, > 0 and < 8, 0x85, var high,
                0xA9, 0, 0x8D, 6, 0x20, 0xA9, 0, 0x8D, 6, 0x20, 0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, var pointer,
                0xC8, 0xD0, 0xF8, 0xE6, var increment, 0xA5, var check, 0xC9, <= 8, 0xD0, 0xF0, 0x4C, 0, var page, ..] ||
                high != low + 1 || low != pointer || high != increment || high != check || page != reset[offset + 7] ||
                reset[offset + 36] <= page)
            {
                continue;
            }
            var size = (reset[offset + 36] - page) * 256;
            return PatternTable(patterns[..Math.Min(size, patterns.Length)], page << 8);
        }
        return [];
    }

    private List<Launch> PatternTable(ReadOnlySpan<byte> code, int address)
    {
        for (var start = 0; start + 20 <= code.Length; start++)
        {
            var offset = start;
            var handlers = new Dictionary<int, Launch>();
            while (code[offset..] is [0xA9, >= 0x80, 0x8D, _, 0x68, 0x4C or 0x6C, _, >= 0x80, ..])
            {
                var handler = Jump(code[(offset + 5)..], [code[offset + 1]], true);
                if (handler is null)
                {
                    break;
                }
                handlers.Add(address + offset, handler);
                offset += 8;
            }
            if (handlers.Count < 2)
            {
                continue;
            }
            var games = new List<Launch>();
            while (offset + 2 <= code.Length && handlers.Remove(Word(code[offset..]), out var game))
            {
                games.Add(game);
                offset += 2;
            }
            if (handlers.Count == 0)
            {
                return games;
            }
        }
        return [];
    }

    private List<Launch> CopiedHandlers(ReadOnlySpan<byte> code)
    {
        if (code is [0xAD, _, < 8, 0xD0, 10, 0x20, _, _, 0xA9, var value, 0x85, var flag, 0x6C, 0xFC, 0xFF, ..] &&
            CopyLauncher(code[15..]) && code[35..] is [0xA9, >= 0x80, 0x8D, _, 0x68, ..] &&
            ClearsBeforeReset(code[40..]) && cartridge.ResetVector >= 0x8000)
        {
            var reset = cartridge.ProgramRom.Span[cartridge.ProgramOffset(cartridge.ResetVector)..];
            if (reset is [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
                0xA5, var address, 0xC9, var expected, 0xD0, 3, 0x4C, _, >= 0x80, ..] &&
                flag == address && expected == value)
            {
                return [new Launch([0], true, Word(reset[20..])), new Launch([code[36]], true, null)];
            }
        }
        if (code is [0x8D, 0, 0xE0, 0x85, _, 0x4C, _, >= 0x80, ..] && CopyLauncher(code[8..]) &&
            code[28..] is [0xA2, >= 0x80, 0xAD, _, < 8, 0xC9, 1, 0xF0, 2, 0xA2, >= 0x80, 0x8E, _, 0x68, ..] &&
            ClearsBeforeReset(code[42..]))
        {
            return [
                new Launch([0x80], true, Word(code[6..])),
                new Launch([code[29]], true, null),
                new Launch([code[38]], true, null)
            ];
        }
        if (code is [0xAD, var low, < 8, 0xC9, < 16, 0xD0, 0x13, 0x20, _, _, 0xA9, 0x80, 0x8D, 1, 0xA0,
            0xA9, >= 0x80, 0x8D, _, 0x68, 0x4C, _, >= 0x80, 0x4C, _, _, ..] && CopyLauncher(code[26..]) &&
            code[46..] is [0xAD, var loaded, var page, ..] && low == loaded && code[2] == page)
        {
            return BranchChoices(code[46..], Word(code[30..]), code[4], new Launch([code[16]], true, Word(code[21..])));
        }
        return [];
    }

    private bool CopyLauncher(ReadOnlySpan<byte> code) =>
        code is [0x20, _, _, 0x4C, _, < 8, 0xA2, 0, 0xBD, _, _, 0x9D, _, < 8, 0xE8, 0xE0, > 0,
            0xD0 or 0x90, 0xF5, 0x60, ..] && Word(code[4..]) == Word(code[12..]) && Word(code[9..]) == Word(code[1..]) + 14;

    private bool ClearsBeforeReset(ReadOnlySpan<byte> code)
    {
        if (code is not [0xA0, 0, 0xA2, 0, 0xA9, 0, 0x95, 0, ..])
        {
            return false;
        }
        code = code[8..];
        while (code is [0x9D, 0, < 8, ..])
        {
            code = code[3..];
        }
        return code is [0xCA, 0xD0, _, 0x6C, 0xFC, 0xFF, ..] or
            [0xCA, 0xD0, _, 0x8D, 0, 0xE0, 0x6C, 0xFC, 0xFF, ..];
    }

    private List<Launch> BranchChoices(ReadOnlySpan<byte> code, int start, int direct, Launch special)
    {
        var addresses = new Dictionary<int, int>();
        var offset = 3;
        while (code[offset..] is [0xC9, < 16, 0xF0, < 0x80, ..])
        {
            var index = code[offset + 1];
            if (index == direct || !addresses.TryAdd(index, offset + 4 + code[offset + 3]))
            {
                return [];
            }
            offset += 4;
        }
        var count = addresses.Count + 2;
        var tail = offset + 8 * (count - 1);
        if (count is < 3 or > 16 || direct >= count || tail + 5 > code.Length ||
            code[tail..] is not [0xA9, 0x80, 0x8D, 1, 0xA0, ..] || !ClearsBeforeReset(code[(tail + 5)..]))
        {
            return [];
        }
        var games = new List<Launch>();
        var used = new HashSet<int>();
        for (var index = 0; index < count; index++)
        {
            if (index == direct)
            {
                games.Add(special);
                continue;
            }
            var target = addresses.GetValueOrDefault(index, offset);
            if (target < offset || target >= tail || (target - offset) % 8 != 0 || !used.Add(target) ||
                code[target..] is not [0xA9, >= 0x80, 0x8D, _, 0x68, 0x4C, _, _, ..] ||
                Word(code[(target + 6)..]) != start + tail)
            {
                return [];
            }
            games.Add(new Launch([code[target + 1]], true, null));
        }
        return games;
    }
}
