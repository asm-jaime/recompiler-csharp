using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class ParallelLaunchSplit(NromCartridge cartridge)
{
    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var start = 0; start + 16384 <= program.Length; start += 16384)
        {
            var menu = program.Slice(start, 16384);
            var games = cartridge.MapperNumber switch
            {
                58 => EightByteRecords(menu),
                212 => SmallColumns(menu),
                _ => throw new InvalidDataException("Unsupported menu board.")
            };
            if (games.Length > 0)
            {
                return games;
            }
        }
        if (cartridge.MapperNumber == 212)
        {
            return new RangeLaunchSplit(cartridge).Extract();
        }
        return [];
    }

    private byte[][] SmallColumns(ReadOnlySpan<byte> menu)
    {
        for (var index = 0; index + 35 <= menu.Length; index++)
        {
            var code = menu[index..];
            if (code is not [0xA6, _, 0xBD, _, >= 0xC0, 0x85, var low, 0xBD, _, >= 0xC0, 0x85, var high,
                0xBD, _, >= 0xC0, 0x18, 0x69, var bias, 0xAA, 0xA5, _, 0xA4, _, 0x4C, _, < 8,
                0x9D, 0, 0x80, 0x8E, 0, 0x50, 0x6C, var pointer, 0, ..] || low + 1 != high || low != pointer)
            {
                continue;
            }
            var banks = Word(code[13..]) - 0xC000;
            var addresses = Word(code[3..]) - 0xC000;
            var count = addresses - banks;
            if (count is < 2 or > 128 || Word(code[8..]) != addresses + 0xC000 + count ||
                addresses + 2 * count > menu.Length)
            {
                throw new InvalidDataException("Invalid indexed launch columns.");
            }
            var records = new (ushort, byte, ushort)[count];
            for (var slot = 0; slot < count; slot++)
            {
                var value = (byte)(menu[banks + slot] + bias);
                var entry = (ushort)(menu[addresses + slot] | (menu[addresses + count + slot] << 8));
                records[slot] = ((ushort)(0x8000 + value), value, entry);
            }
            return new MappedGame(cartridge).Launch(records);
        }
        return IndexedLists(menu);
    }

    private byte[][] IndexedLists(ReadOnlySpan<byte> menu)
    {
        ReadOnlySpan<byte> pattern = [0xB1, 0, 0x0A, 0xA8, 0xB9];
        var position = menu.IndexOf(pattern);
        if (position < 25 || position + 42 > menu.Length)
        {
            return [];
        }
        var code = menu[(position - 25)..];
        if (code is not [0xA9, var endLow, 0x85, 0, 0xA9, var endHigh, 0x85, 1, 0xA4, var index, 0xB1, 0, 0x8D, 1, 4,
            0xA2, var low, 0x86, 0, 0xA9, var high, 0x85, 1, 0xA4, var same, ..] || index != same ||
            code[29..] is not [0xB9, _, _, 0x8D, 6, 4, 0xB9, _, _, 0x8D, 7, 4,
                0xB9, _, _, 0x8D, 9, 4, 0xB9, _, _, 0x8D, 10, 4, 0x98, 0xAA, ..])
        {
            return [];
        }
        var choices = (high << 8) | low;
        var length = Math.Min(256, ((endHigh << 8) | endLow) - choices);
        var registers = Word(code[30..]);
        var entries = Word(code[42..]);
        var count = (entries - registers) / 2;
        if (length < 2 || count is < 2 or > 128 || entries != registers + count * 2 ||
            Word(code[36..]) != registers + 1 || Word(code[48..]) != entries + 1)
        {
            throw new InvalidDataException("Inconsistent mapper 212 launch table dimensions.");
        }
        var addresses = Table(menu, registers, count * 2);
        var targets = Table(menu, entries, count * 2);
        var records = new List<(ushort, byte, ushort)>();
        var used = new HashSet<int>();
        foreach (var choice in Table(menu, choices, length))
        {
            if (choice >= count)
            {
                throw new InvalidDataException("Mapper 212 selection is outside the launch tables.");
            }
            if (used.Add(choice))
            {
                records.Add((Word(addresses[(choice * 2)..]), 0, Word(targets[(choice * 2)..])));
            }
        }
        return new MappedGame(cartridge).Launch(records, menu);
    }

    private byte[][] EightByteRecords(ReadOnlySpan<byte> menu)
    {
        ReadOnlySpan<byte> lookup = [0xB1, 0, 0x0A, 0x0A, 0x0A, 0xA8, 0xB9];
        ReadOnlySpan<byte> build = [0xAD, 0x32, 4, 0x8D, 6, 4, 0xAD, 0x33, 4, 0x8D, 8, 4, 0xAD, 0x34, 4, 0x8D, 9, 4,
            0xAD, 0x35, 4, 0x8D, 11, 4, 0xAD, 0x36, 4, 0x8D, 12, 4];
        var position = menu.IndexOf(lookup);
        if (position < 0 || position + 18 > menu.Length || menu.IndexOf(build) < 0 ||
            menu[(position + 9)..] is not [0x9D, 0x30, 4, 0xC8, 0xE8, 0xE0, 8, 0xD0, 0xF4, ..])
        {
            return CursorSettings(menu);
        }
        var table = Word(menu[(position + 7)..]);
        var records = new List<(ushort, byte, ushort)>();
        for (var index = 0; index < 32; index++)
        {
            var row = Table(menu, table + index * 8, 8);
            if (row.IndexOfAnyExcept((byte)0xFF) < 0 || row.IndexOfAnyExcept((byte)0) < 0)
            {
                break;
            }
            records.Add((Word(row[3..]), row[2], Word(row[5..])));
        }
        return new MappedGame(cartridge).Launch(records, menu);
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);

    private ReadOnlySpan<byte> Table(ReadOnlySpan<byte> page, int pointer, int length)
    {
        var offset = pointer & 0x3FFF;
        if (pointer is < 0x8000 or > 0xFFFF || offset + length > page.Length)
        {
            throw new InvalidDataException("Launch table outside the menu bank.");
        }
        return page.Slice(offset, length);
    }
}
