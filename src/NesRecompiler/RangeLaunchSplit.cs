using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class RangeLaunchSplit(NromCartridge cartridge)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..16384];

    public byte[][] Extract()
    {
        ReadOnlySpan<byte> launcher = [0x9D, 0, 0x80, 0x6C, 0, 0, 0xA9];
        var position = Menu.IndexOf(launcher);
        if (position < 0)
        {
            return new PagedLaunchSplit(cartridge).Extract();
        }
        var copy = Menu[position..];
        if (copy is not [_, _, _, _, _, _, _, _, 0x85, var pointer, 0xA9, >= 0xC0, 0x85, var high, 0xA0, 0,
            0xB1, var from, 0x99, 0, 4, 0xC8, 0xC0, 6, 0xD0, 0xF6, ..] ||
            pointer != from || high != pointer + 1 || (copy[7] | (copy[11] << 8)) != position + 0xC000)
        {
            return [];
        }
        for (var offset = 26; offset < 96 && offset + 12 <= copy.Length; offset++)
        {
            if (copy[offset..] is not [0xA9, var low, 0x85, 0, 0xA9, >= 0x80, 0x85, 1, 0xA5, var cursor, 0xC9, _, ..])
            {
                continue;
            }
            var target = (ushort)(low | (copy[offset + 5] << 8));
            var count = Count(cursor);
            var games = new byte[count][];
            for (var index = 0; index < count; index++)
            {
                var branch = Branch(position + offset + 10, index);
                games[index] = Choice(branch, cursor, (byte)index, target);
            }
            return games;
        }
        return [];
    }

    private int Count(int cursor)
    {
        for (var offset = 0; offset + 13 <= Menu.Length; offset++)
        {
            if (Menu[offset..] is [0xA6, var variable, 0xE8, 0x86, var same, 0xE0, >= 2, 0x90, 4, 0xA2, 0,
                0x86, var reset, ..] && variable == cursor && variable == same && reset == variable)
            {
                return Menu[offset + 6];
            }
        }
        throw new InvalidDataException("Missing range selector size.");
    }

    private int Branch(int position, int index)
    {
        while (position + 4 <= Menu.Length && Menu[position] == 0xC9)
        {
            var limit = Menu[position + 1];
            position += 2;
            while (position + 2 <= Menu.Length && Menu[position] is 0x90 or 0xF0)
            {
                if (Menu[position] == 0x90 && index < limit || Menu[position] == 0xF0 && index == limit)
                {
                    return position + 2 + (sbyte)Menu[position + 1];
                }
                position += 2;
            }
        }
        return position;
    }

    private byte[] Choice(int position, byte cursor, byte index, ushort target)
    {
        var setup = new List<byte>();
        ushort call = 0;
        byte? bank = null;
        for (var step = 0; step < 16 && position >= 0 && position < Menu.Length; step++)
        {
            var code = Menu[position..];
            switch (code)
            {
                case [0x20, _, >= 0xC0, ..]:
                    call = Word(code[1..]);
                    position += 3;
                    break;
                case [0xA9, var low, 0x85, 0, ..]:
                    target = (ushort)((target & 0xFF00) | low);
                    position += 4;
                    break;
                case [0xA2, var value, ..]:
                    bank = value;
                    position += 2;
                    break;
                case [0xA5, var selection, 0x38, 0xE9, _, 0x8D, _, < 8, ..] when selection == cursor:
                    setup.AddRange([0xA9, index, 0x85, cursor]);
                    setup.AddRange(code[..8]);
                    position += 8;
                    break;
                case [0xA5, var selection, 0x38, 0xE9, var first, 0xC9, var equal, 0xD0, 2, 0xA2, var alternate, ..]
                    when selection == cursor:
                    if (index - first == equal)
                    {
                        bank = alternate;
                    }
                    position += 11;
                    break;
                case [0xD0, var displacement, ..] when bank is > 0:
                    position += 2 + (sbyte)displacement;
                    break;
                case [0x4C, _, >= 0xC0, ..]:
                    position = Word(code[1..]) - 0xC000;
                    break;
                case [0x4C, 0, 4, ..] when bank is { } register:
                    return Game(cursor, index, target, register, setup, call);
                default:
                    throw new InvalidDataException("Invalid indexed launch descriptor.");
            }
        }
        throw new InvalidDataException("Missing game bank switch.");
    }

    private byte[] Game(byte cursor, byte index, ushort target, byte register, List<byte> setup, ushort call)
    {
        var mapped = new MappedGame(cartridge);
        var mapper = mapped.CreateMapper();
        mapper.Write((ushort)(0x8000 | register), 0, 0);
        var game = mapped.Extract(mapper, target);
        if (call != 0)
        {
            var startup = new StartupRoutine(cartridge).Subroutine(cartridge.ProgramRom[..16384], call,
                cursor, index, register, target);
            return new RamLaunch().WithStartup(game, startup);
        }
        if (setup.Count > 0)
        {
            setup.AddRange([0xA2, register, 0x4C, (byte)target, (byte)(target >> 8)]);
            return new RamLaunch().WithStartup(game, setup.ToArray());
        }
        return game;
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
