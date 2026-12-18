using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class LowWindowSplit
{
    private const int Size = 32768;

    public byte[][] Extract(ReadOnlySpan<byte> program, bool vertical)
    {
        for (var page = 0; page + 8192 <= program.Length; page += 8192)
        {
            var menu = program.Slice(page, 8192);
            for (var offset = 0; offset + 17 <= menu.Length; offset++)
            {
                var code = menu[offset..];
                if (code is not [0xA5, var cursor, 0x0A, 0xAA, 0xBD, _, >= 0x60 and < 0x80, 0x85, var low,
                    0xBD, _, >= 0x60 and < 0x80, 0x85, var high, 0x6C, var pointer, 0, ..] ||
                    low + 1 != high || low != pointer || Word(code[5..]) + 1 != Word(code[10..]))
                {
                    continue;
                }
                var table = Word(code[5..]) - 0x6000;
                var count = Count(menu, cursor);
                if (count < 2 || table + 2 * count > menu.Length)
                {
                    throw new InvalidDataException("Invalid low window selection count.");
                }
                var games = new byte[count][];
                for (var index = 0; index < count; index++)
                {
                    var target = Word(menu[(table + index * 2)..]) - 0x6000;
                    if (target < 0 || target >= menu.Length)
                    {
                        throw new InvalidDataException("Invalid low window bank selector.");
                    }
                    games[index] = Launch(program, menu, target, vertical);
                }
                return games;
            }
        }
        return [];
    }

    private int Count(ReadOnlySpan<byte> menu, byte cursor)
    {
        for (var offset = 0; offset + 13 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0xA5, var read, 0x18, 0x69, 1, 0xC9, var count, 0xD0, 2, 0xA9, 0, 0x85, var write, ..] &&
                read == cursor && write == cursor)
            {
                return count;
            }
        }
        return 0;
    }

    private byte[] Launch(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, int target, bool vertical)
    {
        var code = menu[target..];
        if (code is not [0xA9, var bank, 0x8D, 0, 0x80, ..] || (bank + 1) * Size > program.Length)
        {
            throw new InvalidDataException("Missing low window program.");
        }
        var group = program.Slice(bank * Size, Size);
        if (code[5..] is [0x4C, _, >= 0x80, ..])
        {
            var entry = Word(code[6..]);
            var game = Graphics(program, menu, group, bank, entry, vertical);
            if (game.Length != 0)
            {
                return game;
            }
            return new GameImage().Create(0, vertical, group, [], entry);
        }
        if (code[5..] is [0xA9, 0, 0x8D, 0x15, 0x40, 0x8D, 0, 0x20, 0x8D, 1, 0x20,
                0xA9, var selected, 0x4C, _, >= 0x80, ..] && selected == bank && (bank & 1) == 0 &&
            (bank + 2) * Size <= program.Length)
        {
            var entry = Word(code[19..]);
            if (group[(entry - 0x8000)..] is [0x8D, 0, 0x80, 0x4C, _, >= 0x80, ..])
            {
                return new GameImage().Create(241, vertical, program.Slice(bank * Size, 2 * Size), [], entry + 3);
            }
        }
        throw new InvalidDataException("Unknown low window program launch.");
    }

    private byte[] Graphics(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, ReadOnlySpan<byte> group,
        byte bank, int entry, bool vertical)
    {
        for (var call = 0; call + 3 <= group.Length; call++)
        {
            if (group[call..] is not [0x20, _, >= 0x60 and < 0x80, ..])
            {
                continue;
            }
            var address = Word(group[(call + 1)..]);
            var vector = menu[(address - 0x6000)..];
            if (vector is not [0x4C, _, >= 0x60 and < 0x80, ..])
            {
                continue;
            }
            var service = menu[(Word(vector[1..]) - 0x6000)..];
            var prefix = 0;
            if (service is [0x29, _, ..])
            {
                prefix = 2;
            }
            if (service[prefix..] is not [0xCD, var low, < 8 and var high, 0xD0, 1, 0x60, 0x8D, _, _, ..])
            {
                continue;
            }
            ReadOnlySpan<byte> restore = [0xA9, bank, 0x8D, 0, 0x80];
            var back = service[..Math.Min(128, service.Length)].IndexOf(restore);
            if (back < 12)
            {
                continue;
            }
            var end = service[(back + 5)..].IndexOf((byte)0x60);
            if (end is < 0 or > 32)
            {
                throw new InvalidDataException("Unterminated low window graphics routine.");
            }
            var routine = service[..(back + 6 + end)].ToArray();
            routine[back + 1] = 0;
            var source = Rebase(ref routine, back);
            if ((source + 1) * Size > program.Length)
            {
                throw new InvalidDataException("Missing game graphics bank.");
            }
            var combined = new byte[2 * Size];
            group.CopyTo(combined);
            program.Slice(source * Size, Size).CopyTo(combined.AsSpan(Size));
            var game = new GameImage().Create(241, vertical, combined, [], entry);
            byte[] startup = [0xA9, 0xFF, 0x8D, low, high,
                0xA2, (byte)(routine.Length - 1), 0xBD, 19, 0x70, 0x9D, (byte)address, (byte)(address >> 8),
                0xCA, 0x10, 0xF7, 0x4C, (byte)entry, (byte)(entry >> 8)];
            return new RamLaunch().WithStartup(game, [.. startup, .. routine]);
        }
        return [];
    }

    private int Rebase(ref byte[] routine, int back)
    {
        for (var offset = 0; offset + 5 <= back; offset++)
        {
            var code = routine.AsSpan(offset);
            if (code is [0xA9, var bank, 0x8D, 0, 0x80, ..])
            {
                code[1] = 1;
                return bank;
            }
            if (code is [0xA0, 0, 0x8C, 0, 0x80, 0x8C, 6, 0x20, 0x8C, 6, 0x20, 0x84, 0, ..])
            {
                code[1] = 1;
                routine = [.. routine.AsSpan(0, offset + 5), 0x88, .. code[5..]];
                return 0;
            }
        }
        throw new InvalidDataException("Missing low window graphics switch.");
    }

    private ushort Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
