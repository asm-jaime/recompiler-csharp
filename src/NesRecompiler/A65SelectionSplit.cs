using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class A65SelectionSplit(NromCartridge cartridge)
{
    private const int Bank = 16384;
    private const int Group = 8 * Bank;

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var page = 0; page + Bank <= program.Length; page += Bank)
        {
            var menu = program.Slice(page, Bank);
            for (var offset = 0; offset + 20 <= menu.Length; offset++)
            {
                var code = menu[offset..];
                if (code is not [0xA6, var cursor, 0xBD, _, >= 0x80, 0x85 or 0x8D, var destination, ..])
                {
                    continue;
                }
                var stride = 5;
                var ram = (int)destination - 1;
                if (code[5] == 0x8D)
                {
                    stride++;
                    ram += code[7] << 8;
                }
                if (ram is < 0 or > 0x7F8 || code.Length < 5 + 3 * stride ||
                    !ReadColumn(code[(2 + stride)..], stride, ram + 7) ||
                    !ReadColumn(code[(2 + stride * 2)..], stride, ram + 6) || code[2 + stride * 3] != 0x4C)
                {
                    continue;
                }
                var settings = Offset(code[3..]);
                var high = Offset(code[(3 + stride)..]);
                var low = Offset(code[(3 + 2 * stride)..]);
                var launch = Offset(code[(3 + 3 * stride)..]);
                var columns = high - settings;
                if (columns is < 2 or > 32 || low != high + columns || launch != low + columns ||
                    settings < 8 || launch >= menu.Length ||
                    menu[(settings - 8)..] is not [0xA9, _, 0x8D, _, >= 0x80, 0x4C, _, >= 0x80, ..])
                {
                    continue;
                }
                var count = Count(menu[..offset], cursor);
                if (count < 2 || count > columns)
                {
                    throw new InvalidDataException("Invalid A65 game selection count.");
                }
                var games = new byte[count][];
                for (var index = 0; index < count; index++)
                {
                    var value = menu[settings + index];
                    var entry = menu[low + index] | (menu[high + index] << 8);
                    var setup = Setup(menu, launch, cursor, ram, index);
                    games[index] = Create(menu.Slice(settings - 8, 8), value, entry, setup);
                }
                return games;
            }
        }
        return [];
    }

    private int Offset(ReadOnlySpan<byte> address) => BinaryPrimitives.ReadUInt16LittleEndian(address) & 0x3FFF;

    private bool ReadColumn(ReadOnlySpan<byte> code, int stride, int destination)
    {
        if (code is not [0xBD, _, >= 0x80, ..])
        {
            return false;
        }
        return stride switch
        {
            5 => code[3] == 0x85 && code[4] == destination,
            _ => code[3] == 0x8D && BinaryPrimitives.ReadUInt16LittleEndian(code[4..]) == destination
        };
    }

    private int Count(ReadOnlySpan<byte> code, byte cursor)
    {
        for (var index = code.Length - 8; index >= 0; index--)
        {
            if (code[index..] is [0xA5, var read, 0xC9, var last, 0xF0, _, 0xE6, var increment, ..] &&
                read == cursor && increment == cursor)
            {
                return last + 1;
            }
        }
        return 0;
    }

    private byte[] Setup(ReadOnlySpan<byte> menu, int offset, byte cursor, int ram, int index)
    {
        if (menu[offset..] is not [0xA6, var selected, ..] || selected != cursor)
        {
            throw new InvalidDataException("Missing A65 game setup.");
        }
        offset += 2;
        while (menu[offset..] is [0xE0, var slot, 0xF0, < 128 and var skip, ..])
        {
            offset += 4;
            if (index == slot)
            {
                offset += skip;
                break;
            }
        }
        ReadOnlySpan<byte> jump = [0x4C, (byte)ram, (byte)(ram >> 8)];
        if (offset + 3 > menu.Length || menu[offset..].IndexOf(jump) is not (>= 0 and <= 64 and var length))
        {
            throw new InvalidDataException("Invalid A65 game setup.");
        }
        var code = menu.Slice(offset, length);
        if (code is [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, 0xE0, > 0 and var size, 0xD0, 0xF5])
        {
            var source = Offset(code[3..]);
            if (source + size > menu.Length)
            {
                throw new InvalidDataException("Truncated A65 bank switch routine.");
            }
            var setup = new byte[length + size + 3];
            code.CopyTo(setup);
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(3), (ushort)(0x7000 + length + 3));
            setup[length] = 0x4C;
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(length + 1), (ushort)(0x7000 + setup.Length));
            menu.Slice(source, size).CopyTo(setup.AsSpan(length + 3));
            return setup;
        }
        return code.ToArray();
    }

    private byte[] Create(ReadOnlySpan<byte> template, byte value, int entry, byte[] setup)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(template[3..]), value, 0);
        var start = mapper.ProgramOffset(0x8000) / Group * Group;
        if (start < 0 || start + Group > cartridge.ProgramRom.Length)
        {
            throw new InvalidDataException("Missing A65 program group.");
        }
        var size = Group;
        if ((value & 0x40) != 0 && start % (2 * Group) == 0 && start + 2 * Group <= cartridge.ProgramRom.Length &&
            SharedSwitch(cartridge.ProgramRom.Span.Slice(start, 2 * Group), value))
        {
            size = 2 * Group;
        }
        var game = new GameImage().Create(285, mapper.Vertical, cartridge.ProgramRom.Span.Slice(start, size),
            [], entry, cartridge.Submapper);
        var code = template.ToArray();
        code[1] = value;
        BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(6), (ushort)entry);
        return new RamLaunch().WithStartup(game, [.. setup, .. code]);
    }

    private bool SharedSwitch(ReadOnlySpan<byte> program, byte value)
    {
        const int pair = Bank * 2;
        for (var offset = 0; offset + 7 <= pair; offset++)
        {
            var routine = program.Slice(offset, 7);
            if (routine is not [0x09, var flags, 0x8D, _, >= 0x80, 0x68, 0x60] || flags != value)
            {
                continue;
            }
            for (var page = pair; page < program.Length; page += pair)
            {
                if (!program.Slice(page + offset, routine.Length).SequenceEqual(routine))
                {
                    return false;
                }
            }
            return true;
        }
        return false;
    }
}
