namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[] StudyImage(ReadOnlySpan<byte> program, ReadOnlySpan<byte> graphics, int bank, int entry,
        LaunchParameters launch)
    {
        var shared = SharedPatterns(program, graphics, bank, entry, launch);
        if (shared.Length != 0)
        {
            return shared;
        }
        var (patterns, restore) = PatternService(program);
        if (patterns > 0 && patterns < Banks && patterns != bank && restore != patterns)
        {
            for (var size = 2; size <= Banks; size++)
            {
                if (restore % size != 0 || patterns % size == 0)
                {
                    continue;
                }
                var pair = new byte[size * BankSize];
                program.CopyTo(pair);
                Program.Slice(patterns * BankSize, BankSize).CopyTo(pair.AsSpan(patterns % size * BankSize));
                return new GameImage().Create(241, Vertical, pair, graphics, entry);
            }
        }
        ReadOnlySpan<byte> prefix = [0xA9, 0, 0x85, 0x50, 0x85, 0x52, 0xA9];
        var copy = program.IndexOf(prefix);
        if (copy < 0 || program[(copy + 7)..] is not [>= 0x80 and <= 0xFD, 0x85, 0x51, 0xA9, < 7, 0x85,
            0x53, 0xA0, 0, 0xB1, 0x50, 0x91, 0x52, 0xC8, 0xD0, 0xF9, 0xE6, 0x51, 0xE6, 0x53,
            0xA5, 0x51, 0xC9, _, 0x90, 0xEF, ..] || program[copy + 30] != program[copy + 7] + 2)
        {
            return new GameImage().Create(0, Vertical, program, graphics, entry);
        }
        var service = program.Slice((program[copy + 7] & 127) << 8, 512);
        var companions = new HashSet<int> { bank };
        for (var index = 0; index + 6 <= service.Length; index++)
        {
            if (service[index..] is [0xAD, >= 0xF0 and < 0xFA, 0xFF, 0x8D, 0x70, 0x8F, ..])
            {
                var page = program[0x7F00 + service[index + 1]];
                if (page < Banks)
                {
                    companions.Add(page);
                }
            }
        }
        if (companions.Count == 1)
        {
            return new GameImage().Create(0, Vertical, program, graphics, entry);
        }
        for (var size = companions.Count; size <= Banks; size++)
        {
            if (bank % size != 0 || companions.Select(page => page % size).Distinct().Count() != companions.Count)
            {
                continue;
            }
            var packed = new byte[size * BankSize];
            foreach (var page in companions)
            {
                Program.Slice(page * BankSize, BankSize).CopyTo(packed.AsSpan(page % size * BankSize));
            }
            return new GameImage().Create(241, Vertical, packed, graphics, entry);
        }
        throw new InvalidDataException("Cannot retain the bank numbers used by this game.");
    }

    private (int Patterns, int Restore) PatternService(ReadOnlySpan<byte> program)
    {
        for (var index = 0; index + 12 <= program.Length; index++)
        {
            var copy = program[index..];
            if (copy is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x60, ..])
            {
                continue;
            }
            var service = program[(Word(copy[3..]) & 32767)..];
            if (service is [0xA0, var selected, 0xB9, _, >= 0x80, 0x99, _, _, 0xA9, 0, 0x8D, 0, 0x20,
                0x8D, 1, 0x20, ..] && service.Length >= 70 && selected < Banks &&
                Word(service[3..]) == Word(service[6..]) &&
                service[44..] is [0xB1, 0, 0x8D, 7, 0x20, 0xE6, 0, 0xD0, 0xF7, 0xE6, 1, 0xA5, 1, 0xC5,
                    3, 0xD0, 0xEF or 0xF0, 0xA0, 0, 0xB9, _, >= 0x80, 0x99, _, _, 0x60, ..] &&
                Word(service[64..]) == Word(service[67..]))
            {
                var table = (Word(service[3..]) & 32767) + selected;
                if (table < program.Length && program[table] == selected)
                {
                    var restore = Program[selected * BankSize + (Word(service[64..]) & 32767)];
                    return (selected, restore);
                }
            }
        }
        return (-1, -1);
    }

    private byte[] SharedPatterns(ReadOnlySpan<byte> program, ReadOnlySpan<byte> graphics, int bank, int entry,
        LaunchParameters launch)
    {
        for (var index = 0; index + 30 <= program.Length; index++)
        {
            var copy = program[index..];
            if (copy is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xE0, >= 16, 0xD0, 0xF5, 0x60,
                0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, _, 0xA9, 0, 0x8D, 1, 0x20, 0x4C, _, >= 0x80, ..] ||
                (Word(copy[3..]) & 32767) != index + 14 || Word(copy[17..]) != Word(copy[20..]) ||
                program[Word(copy[17..]) & 32767] != 0)
            {
                continue;
            }
            var start = Word(copy[28..]) & 32767;
            var service = Menu[start..];
            if (service is not [0xA5, 0xA0, 0x48, 0xA5, 0xA1, 0x48, 0xA5, 0xA2, 0x48, 0xA5, 0xA3, 0x48, ..] ||
                service.Length < 0xB9 || service[0x4D..] is not [0xA0, _, 0xB9, _, >= 0x80, 0x99, _, _,
                    0xA9, 0, 0x8D, 0, 0x20, ..] || service[0xAC..] is not [0xA2, _, 0xBD, _, >= 0x80,
                    0x9D, _, _, 0xA9, 0, 0x8D, 0, 0x20, ..])
            {
                continue;
            }
            var table = Word(service[0x50..]);
            var end = (table & 32767) + Math.Max(service[0x4E], service[0xAD]) + 1;
            if (Word(service[0x53..]) != table || Word(service[0xAF..]) != table || Word(service[0xB2..]) != table ||
                (table & 32767) < start + 0xB9 || end > BankSize || Menu[(table & 32767) + service[0xAD]] != bank)
            {
                continue;
            }
            var patternBank = Menu[(table & 32767) + service[0x4E]];
            if (patternBank == 0 || patternBank == bank || patternBank >= Banks)
            {
                continue;
            }
            for (var count = 3; count <= Banks; count++)
            {
                if (bank % count == 0 || patternBank % count == 0 || bank % count == patternBank % count)
                {
                    continue;
                }
                var data = new byte[count * BankSize];
                Menu[start..end].CopyTo(data.AsSpan(start));
                program.CopyTo(data.AsSpan(bank % count * BankSize));
                Program.Slice(patternBank * BankSize, BankSize).CopyTo(data.AsSpan(patternBank % count * BankSize));
                launch.Startup.AddRange([0xA9, (byte)bank, 0x8D, 0, 0x80]);
                return new GameImage().Create(241, Vertical, data, graphics, entry);
            }
        }
        return [];
    }
}
