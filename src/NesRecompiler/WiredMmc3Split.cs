using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class WiredMmc3Split(NromCartridge cartridge)
{
    private const int BlockSize = 262144;

    public byte[][] Extract()
    {
        if (cartridge.CharacterRom.Length != cartridge.ProgramRom.Length ||
            cartridge.ProgramRom.Length is not (524288 or 1048576))
        {
            return [];
        }
        var program = cartridge.ProgramRom.Span[^BlockSize..];
        var first = program.ToArray();
        var others = new List<byte[]>();
        for (var offset = 0; offset + 9 < program.Length; offset++)
        {
            if (program[offset..] is not [0xA5, _, 0x29, 0xD0, 0xF0, >= 0x80, ..])
            {
                continue;
            }
            var branch = offset + 6 + (sbyte)program[offset + 5];
            if (branch < 0 || program[branch..] is not [0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var loop = PageOffset(branch, Word(program[(branch + 1)..]));
            if (loop >= offset || program[loop..] is not [0x20, _, >= 0x80, 0xAD, _, < 8, 0x18, 0x65 or 0x6D, ..])
            {
                continue;
            }
            var code = program[(offset + 6)..];
            if (code is [0xA9, _, 0x85, _, ..])
            {
                code = code[4..];
            }
            var cursor = Cursor(code);
            if (cursor < 0)
            {
                continue;
            }
            var count = GameCount(program[loop..offset], cursor);
            if (count < 2)
            {
                continue;
            }
            var handlers = Launcher(program, code, offset);
            if (handlers.IsEmpty)
            {
                continue;
            }
            var selection = Choices(handlers, count);
            if (selection.Count != count - 1)
            {
                continue;
            }
            first[loop] = 0x60;
            others = selection;
        }
        if (others.Count == 0)
        {
            return [];
        }
        var initial = new GameImage().Create(215, true, first, cartridge.CharacterRom.Span[^BlockSize..]);
        return [initial, .. others];
    }

    private int Cursor(ReadOnlySpan<byte> code) => code switch
    {
        [0xA5, var address, 0xF0, _, ..] => address,
        [0xAD, _, < 8, 0xF0, _, ..] => Word(code[1..]),
        _ => -1
    };

    private int GameCount(ReadOnlySpan<byte> loop, int cursor)
    {
        for (var index = 0; index + 10 <= loop.Length; index++)
        {
            var code = loop[index..];
            if (code is [0xA5, var address, 0xC9, >= 2 and <= 8, 0x90, _, 0xA9, 0, 0x85, var stored, ..] &&
                address == cursor && stored == cursor)
            {
                return code[3];
            }
            if (code is [0xAD, _, _, 0xC9, >= 2 and <= 8, 0x90, _, 0xA9, 0, 0x8D, _, _, ..] &&
                Word(code[1..]) == cursor && Word(code[10..]) == cursor)
            {
                return code[4];
            }
        }
        return 0;
    }

    private ReadOnlySpan<byte> Launcher(ReadOnlySpan<byte> program, ReadOnlySpan<byte> code, int offset)
    {
        var begin = code[0] switch { 0xAD => 5, _ => 4 };
        var length = code[begin - 1];
        if (begin + length >= code.Length || code[begin + length] != 0x60)
        {
            return [];
        }
        var action = code.Slice(begin, length);
        if (action is [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x4C, 0, var page] &&
            action[7] == page)
        {
            return At(program, PageOffset(offset, Word(action[3..])));
        }
        if (action is [0x4C, _, >= 0x80])
        {
            return At(program, PageOffset(offset, Word(action[1..])) + 14);
        }
        if (action is [0xA9, _, 0x8D, _, _, 0xA9, var bank, 0x85, _, 0x8D, _, _, 0x4C, _, >= 0x80])
        {
            return At(program, PageOffset(bank * 8192, Word(action[13..])) + 14);
        }
        return [];
    }

    private ReadOnlySpan<byte> At(ReadOnlySpan<byte> program, int offset)
    {
        if (offset >= program.Length || program[offset..] is not [0x78, 0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, ..])
        {
            return [];
        }
        return program[(offset + 9)..];
    }

    private List<byte[]> Choices(ReadOnlySpan<byte> code, int count)
    {
        var handlers = code;
        if (handlers is [0xAD, _, < 8, ..])
        {
            handlers = handlers[3..];
        }
        else if (handlers is [0xA5, _, ..])
        {
            handlers = handlers[2..];
        }
        var offsets = new Dictionary<int, int>();
        var common = 0;
        while (handlers[common..] is [0xC9, >= 2 and <= 8, 0xF0, < 0x80, ..])
        {
            if (!offsets.TryAdd(handlers[common + 1], common + 4 + handlers[common + 3]))
            {
                return [];
            }
            common += 4;
        }
        var choices = new List<byte[]>();
        for (var index = 1; index < count; index++)
        {
            var position = offsets.GetValueOrDefault(index, common);
            if (position >= handlers.Length || index > 1 && position == common)
            {
                return [];
            }
            var game = Game(handlers[position..]);
            if (game is null)
            {
                return [];
            }
            choices.Add(game);
        }
        return choices;
    }

    private byte[]? Game(ReadOnlySpan<byte> handler)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        if (handler is [0xA9, 0 or 0x40, 0x8D, 0, 0x50, ..])
        {
            mapper.WriteLow(0x5000, handler[1]);
            handler = handler[5..];
        }
        if (handler is not [0xA9, var group, 0x8D, 1, 0x50, 0xA9, <= 4, 0x8D, 7, 0x50, ..])
        {
            return null;
        }
        mapper.WriteLow(0x5001, group);
        var startup = handler[10..];
        var length = 0;
        while (startup[length..] is [0xA9, _, 0x8D, _, 0x60, ..] && length < 32)
        {
            length += 5;
        }
        if (startup[length..] is not [0x6C, 0xFC, 0xFF, ..])
        {
            return null;
        }
        var image = new Mmc3Game(cartridge).Extract(mapper, null);
        if (handler[6] == 0 && length == 0)
        {
            return image;
        }
        var entry = Word(image.AsSpan(16 + image[4] * 16384 - 4));
        image[6] = (byte)((image[6] & 15) | 0x70);
        image[7] = 0xD0;
        return new RamLaunch().WithStartup(image, [.. handler[5..10], .. startup[..length], 0x4C,
            (byte)entry, (byte)(entry >> 8)]);
    }

    private int PageOffset(int position, int address) => (position & ~8191) | (address & 8191);

    private int Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
