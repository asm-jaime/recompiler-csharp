namespace NesRecompiler;

internal sealed partial class OneBusSplit
{
    private byte[][] Pair(ReadOnlySpan<byte> program, ReadOnlySpan<byte> boot)
    {
        var reset = Word(boot[^4..]);
        if (reset < FixedBank || boot[(reset - FixedBank)..] is not [0xA2, 0, 0xBD, _, >= 0xC0, 0x9D, 0, 1,
            0xE8, 0xE0, >= 41, 0xD0, 0xF5, 0x4C, 0, 1, ..])
        {
            return [];
        }
        var source = Word(boot[(reset - FixedBank + 3)..]) - FixedBank;
        var transfer = boot[source..];
        if (!Prefix(transfer) || transfer[18..] is not [0xA9, var patterns, 0x8D, 0x1A, 0x20, 0xA9, 5, 0x8D, 11, 0x41,
            0xA9, < 32 and var low, 0x8D, 9, 0x41, 0xA9, var high, 0x8D, 10, 0x41, 0x6C, 0xFC, 0xFF, ..] ||
            (low & 1) != 0 || high != low + 1 || (patterns & 7) != 6)
        {
            return [];
        }
        var menu = program.Slice(low * 8192, 16384);
        for (var offset = 0; offset + 13 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xAD, _, < 8, 0xF0, 4, 0x20, _, >= 0xC0, 0x60, 0x20, _, >= 0xC0, 0x60, ..])
            {
                continue;
            }
            var first = PairSetup(menu, Word(code[10..]));
            var second = PairSetup(menu, Word(code[6..]));
            if (!Prefix(first) || !Prefix(second) ||
                first[18..] is not [0xA9, 0, 0x8D, 0x1A, 0x20, 0xA9, 1, 0x8D, 11, 0x41,
                    0xA9, 62, 0x8D, 9, 0x41, 0xA9, 63, 0x8D, 10, 0x41, 0x4C, _, >= 0xC0, ..] ||
                second[18..] is not [0xA9, var graphics, 0x8D, 0x1A, 0x20, 0xA9, 5, 0x8D, 11, 0x41,
                    0xA9, < 32 and var start, 0x8D, 7, 0x41, 0xA9, var end, 0x8D, 8, 0x41, 0xA9, var third,
                    0x8D, 9, 0x41, 0xA9, var fourth, 0x8D, 10, 0x41, 0x4C, _, >= 0x80, ..] ||
                start == low || (start & 1) != 0 || end != start + 1 || third != start || fourth != end ||
                (graphics & 7) != 6)
            {
                continue;
            }
            var entry = Word(first[39..]);
            var small = Game(program, new Registers(0, 0, start, 5, graphics, 0), new Startup([], []), Word(second[49..]));
            if (small.Length == 0 || entry > 0xFFE7)
            {
                return [];
            }
            var service = boot.Slice(entry - FixedBank, 25);
            for (var chip = 1; chip < program.Length / BootSize; chip++)
            {
                if (!program.Slice((chip + 1) * BootSize - 65536 + entry, service.Length).SequenceEqual(service))
                {
                    return [];
                }
            }
            var banks = program.ToArray();
            var characters = program[..262144].ToArray();
            banks.AsSpan(0, 262144).Clear();
            characters.AsSpan(start * 8192, 16384).Clear();
            characters.AsSpan(low * 8192, 16384).Clear();
            characters.AsSpan((graphics & 0xF8) * 1024, 8192).Clear();
            characters.AsSpan((patterns & 0xF8) * 1024, 8192).Clear();
            var large = new GameImage().Create(256, true, banks, characters, entry);
            return [Launch(large, new Startup([], []), first[8..38], entry), small];
        }
        return [];
    }

    private bool Prefix(ReadOnlySpan<byte> code) =>
        code is [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA9, 0, 0x8D, 0, 0x41, 0xA9, 0, 0x8D, 0x18, 0x20, ..];

    private ReadOnlySpan<byte> PairSetup(ReadOnlySpan<byte> menu, int address)
    {
        var routine = menu[(address - FixedBank)..];
        if (routine is not [0xA9, 0xC0, 0x8D, 0x17, 0x40, 0x8D, 3, 0x41, 0xA2, 0, 0xBD, _,
            >= 0xC0, 0x9D, 0, 3, 0xE8, 0xE0, >= 41, 0xD0, 0xF5, 0x4C, 0, 3, 0x60, ..])
        {
            return [];
        }
        return menu[(Word(routine[11..]) - FixedBank)..];
    }
}
