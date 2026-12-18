using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class OuterHalfSplit
{
    private const int Page = 16384;
    private const int Group = 8 * Page;
    private sealed record Pair(int PageIndex, bool Vertical, int Graphics, int GraphicsSize, int Service);

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        for (var offset = 2 * Group; offset < program.Length; offset += Page)
        {
            var menu = program.Slice(offset, Page);
            for (var position = 0; position + 27 <= menu.Length; position++)
            {
                var copy = menu[position..];
                if (copy is not [0xA2, 0, 0xBD, _, >= 0x80 and < 0xC0, 0x9D, 0, 2, 0xE8, 0xD0, 0xF7,
                    0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xA4, _, 0xBE, _, >= 0x80 and < 0xC0, 0x4C, 0, 2, ..])
                {
                    continue;
                }
                var source = Word(copy[3..]) - 0x8000;
                var table = Word(copy[22..]) - 0x8000;
                if (source + 256 > Page || table + 10 > Page)
                {
                    continue;
                }
                var order = menu.Slice(table, 10);
                var pairs = Pairs(menu.Slice(source, 256));
                if (pairs.Count != 4 || order.ContainsAnyExceptInRange((byte)0, (byte)9) ||
                    order.ToArray().Distinct().Count() != 10)
                {
                    continue;
                }
                var games = new List<byte[]>();
                foreach (var slot in order)
                {
                    var image = slot switch
                    {
                        2 => Game(program[..Group], characters.Slice(2 * Group, Group), vertical),
                        3 => Game(program.Slice(Group, Group), [], vertical),
                        >= 4 and <= 7 => Paired(program[(2 * Group)..], characters[(3 * Group)..], menu, pairs[slot - 4]),
                        _ => []
                    };
                    if (image.Length > 0)
                    {
                        games.Add(image);
                    }
                }
                return games.ToArray();
            }
        }
        return [];
    }

    private List<Pair> Pairs(ReadOnlySpan<byte> code)
    {
        if (code is not [0xD0, 6, 0x8D, 0x80, 0x80, 0x4C, _, >= 0x80,
            0xCA, 0xD0, 6, 0x8D, 0x80, 0xA0, 0x6C, 0xFC, 0xFF, ..])
        {
            return [];
        }
        var position = 17;
        for (var index = 0; index < 2; index++)
        {
            if (code[position..] is not [0xCA, 0xD0, 11, 0xA2, var bank, 0x20, var select, 2, 0x8D, 0x80, 0xC0,
                0x6C, 0xFC, 0xFF, ..] || bank != 128 * index || !GraphicsRoutine(code[select..]))
            {
                return [];
            }
            position += 14;
        }
        var pairs = new List<Pair>();
        for (var index = 0; index < 4; index++)
        {
            if (code[position..] is not [0xCA, 0xD0, (16 or 21 or 27) and var length, 0xA9, (0 or 1) and var mirror,
                0x8D, 0, 0xA0, ..] || position + 3 + length > code.Length)
            {
                return [];
            }
            var body = code.Slice(position + 8, length - 5);
            var service = -1;
            var graphics = index * 32;
            var graphicsSize = 32768;
            if (body is [0xA2, 0, 0xBD, _, >= 0x80 and < 0xC0, 0x9D, 0, 1, 0xE8, 0xD0, 0xF7, ..])
            {
                service = Word(body[3..]) - 0x8000;
                if (service + 256 > Page)
                {
                    return [];
                }
                body = body[11..];
            }
            if (body is [0xA2, < 128 and var first, 0x20, var select, 2, ..] && GraphicsRoutine(code[select..]))
            {
                graphics = first;
                graphicsSize = 8192;
                body = body[5..];
            }
            if (body is not [0xA2, var register, 0x20, var set, 2, 0x8D, 0x80, 0xE0, 0x6C, 0xFC, 0xFF] ||
                register != 0xE0 + index * 2 || graphics != index * 32 ||
                code[set..] is not [0xA0, 6, 0x8C, 0, 0x80, 0x8E, 1, 0x80, 0xC8, 0x8C, 0, 0x80,
                    0xE8, 0x8E, 1, 0x80, 0x60, ..])
            {
                return [];
            }
            pairs.Add(new Pair((register & 15) / 2, mirror == 0, graphics, graphicsSize, service));
            position += 3 + length;
        }
        return pairs;
    }

    private bool GraphicsRoutine(ReadOnlySpan<byte> code) =>
        code is [0xA0, 0, 0x8C, 0, 0x80, 0x8E, 1, 0x80, 0xC8, 0x8C, 0, 0x80, 0xE8, 0xE8, 0xE8, 0x8E, 1, 0x80,
            0xC8, 0x8C, 0, 0x80, 0xE8, 0x8E, 1, 0x80, 0xC0, 5, 0x90, 0xF4, 0x60, ..];

    private byte[] Paired(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, ReadOnlySpan<byte> menu, Pair pair)
    {
        var start = pair.PageIndex * Page;
        byte[] selected = [.. program.Slice(start, Page), .. program.Slice(Group + start, Page)];
        var game = Game(selected, characters.Slice(pair.Graphics * 1024, pair.GraphicsSize), pair.Vertical);
        if (game.Length == 0 || pair.Service < 0)
        {
            return game;
        }
        byte[] startup = [0xA2, 0, 0xBD, 14, 0x70, 0x9D, 0, 1, 0xE8, 0xD0, 0xF7, 0x4C,
            selected[^4], selected[^3], .. menu.Slice(pair.Service, 256)];
        return new RamLaunch().WithStartup(game, startup);
    }

    private byte[] Game(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical)
    {
        var nmi = Word(program[^6..]);
        var reset = Word(program[^4..]);
        if (nmi is < 0x8000 or >= 0xFFFA || reset is < 0x8000 or >= 0xFFFA ||
            program.Length > 32768 && reset < 0xC000 ||
            program[program.Length + reset - 65536] is not (0x4C or 0x78 or 0xD8 or 0xA2))
        {
            return [];
        }
        return new GameImage().Create(4, vertical, program, characters);
    }

    private int Word(ReadOnlySpan<byte> source) => BinaryPrimitives.ReadUInt16LittleEndian(source);
}
