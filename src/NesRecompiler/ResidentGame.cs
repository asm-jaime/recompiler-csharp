using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class ResidentGame
{
    private sealed record Handler(int Offset, byte Latch, byte Value, int? Entry);

    public byte[][] Extract(ReadOnlySpan<byte> program, ReadOnlySpan<byte> characters, bool vertical, bool battery)
    {
        if (!battery && program.Length == 131072 && characters.Length == 131072)
        {
            var choices = new Mmc3Choice().Extract(program, characters, vertical);
            if (choices.Length > 0)
            {
                return choices;
            }
        }
        var reset = Word(program[^4..]);
        if (reset is < 0x8000 or >= 0xFFFA)
        {
            return [];
        }
        var handlers = Handlers(program);
        var singleGroup = program.Length == 131072;
        int? selected = null;
        foreach (var direct in handlers)
        {
            if (direct.Entry is not int entry || Math.Abs(entry - reset) <= 1 || !StartsGame(program, entry))
            {
                continue;
            }
            if (!handlers.Any(other => other.Entry is null && other.Latch == direct.Latch &&
                Math.Abs(direct.Offset - other.Offset) <= 512 &&
                (singleGroup || direct is { Latch: 0x68, Value: 0xC9 } && other.Value == 0)))
            {
                continue;
            }
            if (selected is not null && selected != entry)
            {
                return [];
            }
            selected = entry;
        }
        if (selected is null)
        {
            return [];
        }
        var image = new GameImage();
        if (!singleGroup)
        {
            var first = program[..131072];
            if (battery || characters.Length != program.Length || !StartsGame(first, Word(first[^4..])))
            {
                return [];
            }
            return [image.Create(4, vertical, first, characters[..131072]),
                image.Create(4, vertical, program[131072..], characters[131072..], selected)];
        }
        var game = image.Create(4, vertical, program, characters, selected);
        if (battery)
        {
            game[6] |= 2;
        }
        return [game];
    }

    public bool StartsGame(ReadOnlySpan<byte> program, int entry)
    {
        if (entry is < 0xC000 or >= 0xFFFA)
        {
            return false;
        }
        return program[(program.Length + entry - 65536)..] is
            [0x78, 0xD8, 0xA2 or 0xA9 or 0xA0 or 0xEA, ..] or
            [0xD8, 0x78, 0xA2 or 0xA9, ..] or
            [0x78, 0xA9, 0, 0x8D, 0, 0x20 or 0x80 or 0xE0, ..];
    }

    private List<Handler> Handlers(ReadOnlySpan<byte> program)
    {
        var result = new List<Handler>();
        for (var position = 0; position + 8 <= program.Length; position++)
        {
            var code = program[position..];
            if (code[0] != 0xA9)
            {
                continue;
            }
            if (code is [_, 0x12, 0x8D, 0x10, 0x50, 0xA9, var outer, 0x8D, 0x11, 0x50,
                0xA9, var graphics, 0x8D, 0x12, 0x50, 0xA2, 6, 0xA0, _, 0x8E, 0, 0x80, 0x8C, 1, 0x80,
                0xE8, 0xC8, 0x8E, 0, 0x80, 0x8C, 1, 0x80, 0x4C, _, >= 0xC0, ..])
            {
                var address = Word(code[34..]);
                if (outer != 0 && graphics != 0)
                {
                    result.Add(new Handler(position, 0x50, outer, address));
                }
                if (outer == 0 && graphics == 0 && program[(program.Length + address - 65536)..] is
                    [0x18, 0x8D, 0x11, 0x50, 0xA9, 0, 0x8D, 0x12, 0x50, 0x4C, _, >= 0xC0, ..])
                {
                    result.Add(new Handler(position, 0x50, outer, null));
                }
                continue;
            }
            var length = code switch
            {
                [_, _, 0x8D, 0 or 0x81 or 0x91 or 0xA1, 0x68, ..] => 5,
                [_, _, 0x8D, <= 3, 0x60, ..] => 5,
                [_, _, 0x8D, 0xF2, 0x5F, ..] => 5,
                [_, 0x80, 0x8D, 1, 0xA0, 0x8E, 0, 0x60, ..] => 8,
                _ => 0
            };
            if (length == 0)
            {
                continue;
            }
            var jump = code[length..];
            if (jump is [0xA5, 0, 0x8D, 0, 0xA0, ..] or [0xA9, _, 0x8D, 1, 0xA0, ..])
            {
                jump = jump[5..];
            }
            for (var padding = 0; padding < 4 && jump is [0xEA, ..]; padding++)
            {
                jump = jump[1..];
            }
            var latch = code[length - 1];
            if (jump is [0x4C, _, >= 0xC0, ..])
            {
                result.Add(new Handler(position, latch, code[1], Word(jump[1..])));
            }
            else if (jump is [0x6C, 0xFC, 0xFF, ..] || jump is
                [0xAD, 0xFC, 0xFF, 0x85, var low, 0xAD, 0xFD, 0xFF, 0x85, var high, 0x6C, var target, 0, ..] &&
                low + 1 == high && target == low)
            {
                result.Add(new Handler(position, latch, code[1], null));
            }
        }
        return result;
    }

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
