namespace NesRecompiler;

internal sealed partial class OuterBankSplit
{
    private List<Launch> PatternLaunches(ReadOnlySpan<byte> program)
    {
        var patterns = cartridge.CharacterRom.Span;
        if (patterns.IsEmpty)
        {
            return [];
        }
        for (var offset = 0; offset + 22 <= program.Length; offset++)
        {
            var copy = program[offset..];
            if (copy is not [0xAD, 7, 0x20, 0xAD, 7, 0x20, 0x91, var pointer, 0xC8, 0xD0, 0xF8,
                0xE6, var high, 0xA5, var test, 0xC9, 7 or 8, 0xD0, 0xF0, ..] ||
                high != pointer + 1 || high != test ||
                copy.Slice(19, Math.Min(24, copy.Length - 19)).IndexOf((ReadOnlySpan<byte>)[0x4C, 0, 3]) < 0)
            {
                continue;
            }
            var length = (copy[16] - 3) * 256;
            for (var start = 0; start + length <= patterns.Length; start += 512)
            {
                var ram = patterns.Slice(start, length);
                if (ram is not [0x78, 0xD8, ..])
                {
                    continue;
                }
                var games = PatternSelector(ram);
                if (games.Count >= 2)
                {
                    return games;
                }
            }
        }
        return [];
    }

    private List<Launch> PatternSelector(ReadOnlySpan<byte> ram)
    {
        for (var offset = 0; offset + 22 <= ram.Length; offset++)
        {
            var code = ram[offset..];
            if (cartridge.MapperNumber == 45 && code is [0xA5, _, 0x0A, 0x0A, 0x0A, 0xAA, 0xA0, 0,
                0xBD, _, >= 3 and < 8, 0x99, var buffer, 0, 0xE8, 0xC8, 0xC0, 8, 0xD0, 0xF4, 0xA2, 0,
                0xB5, _, 0x8D, 0, 0xA0, 0xA0, _, 0xA2, 1, 0xB5, _, 0x8D, 0, 0x60, 0xE8, 0xE0, 5, 0xD0, 0xF6, ..] &&
                code[23] == buffer && code[32] == buffer)
            {
                return PatternRows(ram, Word(code[9..]) - 0x300);
            }
            if (cartridge.MapperNumber == 176 && code is [0xA5, _, 0x0A, 0xAA, 0xBD, _, >= 3 and < 8, 0x85,
                var pointer, 0xBD, _, _, 0x85, var high, 0xA0, 0, 0xB1, var source, 0x99, 0, 3, 0xC8, 0xC0, >= 23,
                0x90, 0xF5 or 0xF6, ..] && pointer == source && high == pointer + 1 && Word(code[10..]) == Word(code[5..]) + 1)
            {
                return PatternPointers(ram, Word(code[5..]) - 0x300);
            }
            if (cartridge.MapperNumber == 45 && code is [0xA5, _, 0x0A, 0xA8, 0xAD, _, >= 3 and < 8, 0x85, 2,
                0xAD, _, _, 0x85, 3, 0xB1, 2, 0x85, 4, 0xC8, 0xB1, 2, 0x85, 5, 0x6C, 4, 0, ..] &&
                Word(code[10..]) == Word(code[5..]) + 1)
            {
                var directory = Word(code[5..]) - 0x300;
                if (directory + 2 <= ram.Length)
                {
                    return PatternPointers(ram, Word(ram[directory..]) - 0x300);
                }
            }
        }
        return [];
    }

    private List<Launch> PatternRows(ReadOnlySpan<byte> ram, int table)
    {
        var games = new List<Launch>();
        for (var position = table; position + 8 <= ram.Length; position += 8)
        {
            var row = ram[position..];
            if (row[0] > 1 || (row[4] & 0x40) == 0 || row[5] < 0x80 || row[7] > 1)
            {
                break;
            }
            var entry = (row[5] << 8) | row[6];
            if (row[7] == 0)
            {
                games.Add(new Launch(row[1..5].ToArray(), row[0] == 0, entry));
            }
            else if (entry is >= 0xFFE0 and < 0xFFFF)
            {
                games.Add(new Launch(row[1..5].ToArray(), row[0] == 0, null, entry));
            }
            else
            {
                break;
            }
        }
        return games;
    }

    private List<Launch> PatternPointers(ReadOnlySpan<byte> ram, int table)
    {
        var games = new List<Launch>();
        for (var position = table; position >= 0 && position + 2 <= ram.Length; position += 2)
        {
            var handler = Word(ram[position..]) - 0x300;
            if (handler < 0 || handler + 23 > ram.Length)
            {
                break;
            }
            var code = ram[handler..];
            byte[] registers;
            var vertical = true;
            if (cartridge.MapperNumber == 45 &&
                code is [0xA9, _, 0x8D, 0, 0x60, 0xA9, _, 0x8D, 0, 0x60,
                    0xA9, _, 0x8D, 0, 0x60, 0xA9, _, 0x8D, 0, 0x60, ..] && (code[16] & 0x40) != 0)
            {
                registers = [code[1], code[6], code[11], code[16]];
            }
            else if (cartridge.MapperNumber == 176 &&
                code is [0xA9, 0 or 1, 0x8D, 0, 0xA0, 0xA9, _, 0x8D, 0xF0, 0x5F,
                    0xA9, _, 0x8D, 0xF1, 0x5F, 0xA9, _, 0x8D, 0xF2, 0x5F, ..])
            {
                registers = [code[6], code[11], code[16]];
                vertical = code[1] == 0;
            }
            else
            {
                break;
            }
            var game = Jump(code[20..], registers, vertical);
            if (game is null)
            {
                break;
            }
            games.Add(game);
        }
        return games;
    }
}
