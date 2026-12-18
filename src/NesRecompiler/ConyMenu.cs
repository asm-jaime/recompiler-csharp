using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class ConyMenu
{
    private const int GroupSize = 262144;

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool battery)
    {
        var first = program[..GroupSize];
        var reset = Word(first[^4..]);
        if (reset < 0xC000 || first[(GroupSize - 65536 + reset)..] is not
            [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 0xFF, 0xB1, 0x8D, 0, 0xB0, 0xA2, 0,
            0xBD, 0, >= 0xC0 and <= 0xFD and var page, 0x9D, 0, 2, 0xBD, 0, var second, 0x9D, 0, 3,
            0xBD, 0, var third, 0x9D, 0, 4, 0xE8, 0xD0, 0xEB, 0x4C, 0, 2, ..] ||
            second != page + 1 || third != page + 2)
        {
            return [];
        }
        var menu = first.Slice(GroupSize - 65536 + page * 256, 768);
        for (var position = 0; position + 38 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is [0xC0, 4, 0x90, 2, 0xA0, 0, 0x84, var cursor, 0xA5, _, 0x29, 0xD0, 0xD0, 3, 0x4C, _, _,
                0xA4, var index, 0x98, 0x18, 0x69, _, 0x8D, 3, 0x51, 0xB9, _, _, 0x8D, 0, 0xB0,
                0xB9, _, _, 0x8D, 0, 0x81, ..] && cursor == index)
            {
                var address = Word(code[27..]) - 0x200;
                if (address < position + 41 || address + 8 > menu.Length ||
                    Word(code[33..]) != address + 0x204 || menu[address - 3] != 0x6C)
                {
                    return [];
                }
                var pointer = Word(menu[(address - 2)..]);
                return Games(program, characters, menu.Slice(address, 8), pointer, battery);
            }
        }
        return [];
    }

    private byte[][] Games(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, ReadOnlySpan<byte> rows,
        int pointer, bool battery)
    {
        if (pointer is <= 0xC000 or >= 0xFFF9)
        {
            return [];
        }
        var groups = new HashSet<int>();
        var games = new List<byte[]>();
        for (var index = 0; index < 4; index++)
        {
            var row = rows[index];
            var group = (row >> 4) & 3;
            if (row != group * 0x50 || rows[index + 4] > 1 || !groups.Add(group))
            {
                return [];
            }
            var code = program.Slice(group * GroupSize, GroupSize);
            var address = GroupSize - 65536 + pointer;
            var entry = Word(code[address..]);
            if (code[address - 1] != 0x4C || entry is < 0xC000 or >= 0xFFFA ||
                code[GroupSize - 65536 + entry] != 0x78)
            {
                return [];
            }
            var reset = Word(code[^4..]);
            var start = GroupSize - 65536 + reset;
            if (reset is < 0xE000 or > 0xFFEB ||
                code[start..] is not [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 0xFF, 0xB1, 0x8D, 0 or 0xFF, 0xB0, ..])
            {
                return [];
            }
            var game = new GameImage().Create(83, rows[index + 4] == 0, code,
                characters.Slice(group * GroupSize, GroupSize));
            code.Slice(address - 1, 3).CopyTo(game.AsSpan(16 + start + 12));
            if (battery)
            {
                game[6] |= 2;
            }
            games.Add(game);
        }
        return games.ToArray();
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
