using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CopiedApplications(NromCartridge cartridge)
{
    private const int Bank = 32768;
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..Bank];

    public byte[][] Extract()
    {
        var games = new List<byte[]>();
        var mapped = new MappedGame(cartridge);
        var builder = new GameImage();
        for (var offset = 0; offset + 14 <= Menu.Length; offset++)
        {
            var loop = Menu[offset..];
            var compare = loop switch
            {
                [0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, _, 0xC8, ..] => 0xC0,
                [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, _, 0xE8, ..] => 0xE0,
                _ => 0
            };
            if (compare == 0 || loop[7] is >= 8 and < 0x60 or >= 0x80)
            {
                continue;
            }
            var start = Word(loop[3..]) - 0x8000;
            var length = 256;
            var end = offset + 11;
            if (loop[9..] is not [0xD0, 0xF7, ..])
            {
                if (loop[9] != compare || loop[11..] is not [0xD0, 0xF5, ..])
                {
                    continue;
                }
                length = loop[10];
                end += 2;
            }
            if (!RunsCopy(offset, end, loop[7]))
            {
                continue;
            }
            var body = Menu.Slice(start, Math.Min(length, Menu.Length - start));
            if (body is [0x20, _, >= 0x80, ..])
            {
                body = body[3..];
            }
            body = SkipBlanking(body);
            if (!Select(ref body, out var value))
            {
                continue;
            }
            var mapper = mapped.CreateMapper();
            mapper.Write(0x8000, value, 0);
            var selected = mapper.ProgramOffset(0x8000);
            if (selected <= 0 || selected + Bank > cartridge.ProgramRom.Length || mapper.ProgramOffset(0xFFFF) != selected + Bank - 1)
            {
                continue;
            }
            var program = cartridge.ProgramRom.Span.Slice(selected, Bank);
            body = SkipBlanking(body);
            var entry = body switch
            {
                [0x4C, _, >= 0x80, ..] => Word(body[1..]),
                [0x6C, 0xFC, 0xFF, ..] => Word(program[^4..]),
                _ => 0
            };
            if (entry is < 0x8000 or >= 0xFFFA)
            {
                continue;
            }
            var game = builder.Create(0, mapper.Vertical, program, [], entry);
            builder.ConfigureInput(game, program);
            if (!games.Any(existing => existing.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        if (games.Count < 2)
        {
            return [];
        }
        return games.ToArray();
    }

    private bool RunsCopy(int offset, int end, byte page)
    {
        var next = Menu.Slice(end, Math.Min(16, Menu.Length - end));
        if (next.IndexOf((ReadOnlySpan<byte>)[0x4C, 0, page]) >= 0)
        {
            return true;
        }
        var call = 0x8000 + offset;
        return next[0] == 0x60 && Menu.IndexOf((ReadOnlySpan<byte>)[0x20, (byte)call, (byte)(call >> 8),
            0x4C, 0, page]) >= 0;
    }

    private ReadOnlySpan<byte> SkipBlanking(ReadOnlySpan<byte> code)
    {
        if (code is [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..])
        {
            code = code[8..];
        }
        while (code is [0xEA, ..])
        {
            code = code[1..];
        }
        return code;
    }

    private bool Select(ref ReadOnlySpan<byte> code, out byte value)
    {
        value = 0;
        if (code is [0xA9, _, 0xAC, 0, 0x80, 0x99 or 0x8D, 0, 0x80, ..])
        {
            value = code[1];
            code = code[8..];
            return true;
        }
        if (code is [0xA9, _, 0x8D, 0, 0x80, ..])
        {
            value = code[1];
            code = code[5..];
            return true;
        }
        if (code is not [0xA0, var index, 0xB9, _, >= 0x80, 0x99 or 0x8D, _, _, ..] ||
            code[5] == 0x99 && Word(code[6..]) != Word(code[3..]) ||
            code[5] == 0x8D && Word(code[6..]) != 0x8000)
        {
            return false;
        }
        var table = Word(code[3..]) - 0x8000;
        var step = cartridge.MapperNumber switch { 15 => 2, _ => 1 };
        if (table + index >= Menu.Length || Menu[table + index] != step * index)
        {
            return false;
        }
        value = Menu[table + index];
        code = code[8..];
        return true;
    }

    private int Word(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code);
}
