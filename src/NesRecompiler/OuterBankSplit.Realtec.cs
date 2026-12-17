namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> RamSelectors(ReadOnlySpan<byte> program)
    {
        var patterns = cartridge.CharacterRom.Span;
        if (!patterns.IsEmpty)
        {
            var copied = PatternLauncher(program, patterns);
            if (copied.Count >= 2)
            {
                return copied;
            }
        }
        for (var offset = 0; offset + 16 <= program.Length; offset++)
        {
            var code = program[offset..];
            if (code[0] is 0xAD or 0x8D)
            {
                var handlers = CopiedHandlers(code);
                if (handlers.Count >= 2)
                {
                    return handlers;
                }
            }
            if (code is [0xA2, >= 0x80, 0x4C, _, < 8, ..])
            {
                var selectors = RamBranches(code);
                if (selectors.Count >= 2)
                {
                    return selectors;
                }
            }
            if (code is [0xB9, _, _, 0x8D, 1, var page, 0x4C, 0, var same, ..] && page == same && page < 8)
            {
                var table = SelectorList(code);
                if (table.Count >= 2)
                {
                    return table;
                }
            }
            if (code is [0xA9, >= 0x80, 0x8D, _, >= 0x60 and < 0x80, ..])
            {
                var selections = new List<Launch>();
                while (code is [0xA9, >= 0x80, 0x8D, _, >= 0x60 and < 0x80, _, _, _, ..])
                {
                    var launch = Jump(code[5..], [code[1]], true);
                    if (launch is null)
                    {
                        break;
                    }
                    selections.Add(launch);
                    code = code[8..];
                    if (code is [0xA9, 0x80, 0x8D, 1, 0xA0, ..])
                    {
                        code = code[5..];
                    }
                }
                if (selections.Count >= 2)
                {
                    return selections;
                }
            }
        }
        return [];
    }

    private List<Launch> SelectorList(ReadOnlySpan<byte> code)
    {
        if (code[9..] is not [0xA9, 0, 0x8D, _, >= 0x60 and < 0x80, 0x6C, 0xFC, 0xFF, ..])
        {
            return [];
        }
        var table = code[17..];
        for (var count = 2; count <= 16 && count + 24 <= table.Length; count++)
        {
            var copy = table[count..];
            if (copy is not [0xA0, 0, 0xB9, _, _, 0x99, 0, var destination, 0xC8, 0xC0, _, 0xD0, 0xF5,
                0x4C, 0, var page, 0xA9, var direct, 0x8D, _, >= 0x60 and < 0x80, 0x4C, _, >= 0x80, ..] ||
                destination != code[5] || page != destination || Word(copy[3..]) != Word(code[1..]) + count + 16)
            {
                continue;
            }
            var records = new List<Launch>();
            foreach (var register in table[..count])
            {
                if (register < 0x80)
                {
                    break;
                }
                int? entry = null;
                if (register == direct)
                {
                    entry = Word(copy[22..]);
                }
                records.Add(new Launch([register], true, entry));
            }
            return records;
        }
        return [];
    }

    private List<Launch> RamBranches(ReadOnlySpan<byte> code)
    {
        var offset = 0;
        var targets = new List<int>();
        while (code[offset..] is [0xA2, >= 0x80, 0x4C, _, < 8, ..] && offset < 80)
        {
            targets.Add(Word(code[(offset + 3)..]));
            offset += 5;
        }
        if (targets.Count < 2)
        {
            return [];
        }
        var body = code[offset..];
        var lastFallsThrough = body is [0xA2, >= 0x80, ..];
        if (lastFallsThrough)
        {
            body = body[2..];
        }
        if (body.Length < 42 || !SelectX(body) || !SelectX(body[26..]) || body[39] != 0x4C ||
            body[13..] is not [0xAD, 0xFC, 0xFF, 0x85, var low, 0xAD, 0xFD, 0xFF, 0x85, var high,
                0x6C, var pointer, 0, ..] || low != pointer || high != low + 1)
        {
            return [];
        }
        var indirect = targets.Min();
        var direct = targets.Max();
        if (direct != indirect + 26 || targets.Any(target => target != indirect && target != direct))
        {
            return [];
        }
        var launches = new List<Launch>();
        for (var index = 0; index < targets.Count; index++)
        {
            int? entry = null;
            if (targets[index] == direct)
            {
                entry = Word(body[40..]);
            }
            launches.Add(new Launch([code[index * 5 + 1]], true, entry));
        }
        if (lastFallsThrough)
        {
            launches.Add(new Launch([code[offset + 1]], true, null));
        }
        return launches;
    }

    private bool SelectX(ReadOnlySpan<byte> code) =>
        code is [0xA9, 0x80, 0x8D, _, _, 0x8E, _, >= 0x60 and < 0x80, 0xA9, 0, 0x8D, _, _, ..] &&
        (Word(code[3..]) & 0xE001) == 0xA001 && (Word(code[11..]) & 0xE001) == 0xA001;
}
