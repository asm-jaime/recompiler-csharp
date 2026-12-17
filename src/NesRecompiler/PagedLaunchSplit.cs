using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class PagedLaunchSplit(NromCartridge cartridge)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..16384];

    public byte[][] Extract()
    {
        for (var position = 0; position + 47 <= Menu.Length; position++)
        {
            var code = Menu[position..];
            if (code is not [0xA2, >= 5, 0xBD, _, >= 0xC0, 0x95, var start, 0xCA, 0x10, 0xF8, 0x18,
                0xA5, _, 0x65, var page, 0xC9, > 0, 0xB0, 8, 0xA2, _, 0x8D, _, < 8, 0x4C, var target, 0,
                0xA2, _, 0xE9, _, 0xC9, > 0, 0x90, 0xF2, 0xE9, _, 0xC9, > 0, 0xB0, 6, 0x85, _, 0xA2, _,
                0xD0, 0xE9, ..] || start != target || code[16] != code[30])
            {
                continue;
            }
            var source = Word(code[3..]) - 0xC000;
            if (Menu[source..] is not [0x9D, 0, 0x80, 0x6C, 0xFE, 0xFF, ..])
            {
                continue;
            }
            var count = Count(page, position);
            var games = new byte[count][];
            for (var index = 0; index < count; index++)
            {
                games[index] = Game(code, index);
            }
            return games;
        }
        return [];
    }

    private int Count(byte page, int end)
    {
        for (var position = end - 6; position >= 0; position--)
        {
            var control = Menu[position..end];
            if (control is [0xA5, var load, 0x49, > 0, 0x85, var store, ..] && load == page && store == page)
            {
                return 2 * control[3];
            }
            if (control is [0x18, 0xA5, var cursor, 0x69, > 0, 0xC9, > 0, 0x90, 2, 0xA9, 0, 0x85, var write, ..] &&
                cursor == page && write == page)
            {
                var step = control[4];
                return step * ((control[6] + step - 1) / step);
            }
        }
        throw new InvalidDataException("No page selection control.");
    }

    private byte[] Game(ReadOnlySpan<byte> code, int index)
    {
        var setup = new List<byte>();
        var second = index - code[16];
        var third = second - code[36];
        byte bank;
        if (second < 0 || second < code[32])
        {
            bank = code[20];
            var option = index;
            if (second >= 0)
            {
                bank = code[28];
                option = second;
            }
            setup.AddRange([0xA9, (byte)option, 0x8D, code[22], code[23]]);
        }
        else if (third < code[38])
        {
            bank = code[44];
            setup.AddRange([0xA9, (byte)third, 0x85, code[42]]);
        }
        else
        {
            bank = LastGroup(code[47..], third, setup);
        }
        var mapping = new MappedGame(cartridge);
        var mapper = mapping.CreateMapper();
        mapper.Write((ushort)(0x8000 | bank), 0, 0);
        var target = Word(mapping.Program(mapper)[^2..]);
        var game = mapping.Extract(mapper, target);
        setup.AddRange([0xA2, bank, 0x4C, (byte)target, (byte)(target >> 8)]);
        return new RamLaunch().WithStartup(game, setup.ToArray());
    }

    private byte LastGroup(ReadOnlySpan<byte> code, int index, List<byte> setup)
    {
        if (code is not [0xE9, _, ..] || index < code[1] || index - code[1] > 255)
        {
            throw new InvalidDataException("Invalid option range.");
        }
        var option = (byte)(index - code[1]);
        if (code is [_, _, 0x85, var choice, 0xA8, 0xB9, _, >= 0xC0, 0x85, var data, 0xA2, var bank, 0xD0, 0xDB, ..])
        {
            var offset = Word(code[6..]) - 0xC000 + option;
            if (offset >= Menu.Length)
            {
                throw new InvalidDataException("Selection table outside the menu.");
            }
            setup.AddRange([0xA9, option, 0x85, choice, 0xA8, 0xA9, Menu[offset], 0x85, data]);
            return bank;
        }
        if (code is [_, _, 0x48, 0x29, _, 0x8D, _, < 8, 0x68, 0x4A, 0x4A, 0x4A, 0x4A, 9, _, 0x8D, _, < 8,
            0x8D, _, < 8, 0xD8, 0x78, 0xA2, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0xCA, 0x9A, 0xA2, var register,
            0xD0, 0xC4, ..])
        {
            setup.AddRange([0xA9, option]);
            setup.AddRange(code[2..33]);
            return register;
        }
        throw new InvalidDataException("Unrecognized page selection.");
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
