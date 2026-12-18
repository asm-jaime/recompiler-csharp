using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class JyGroupMenu(NromCartridge cartridge)
{
    private const int GroupSize = 262144;

    public byte[][] Extract()
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        if (cartridge.ResetVector < 0xE000)
        {
            return [];
        }
        var start = mapper.ProgramOffset(cartridge.ResetVector);
        var reset = cartridge.ProgramRom.Span.Slice(start, 65536 - cartridge.ResetVector);
        for (var position = 0; position + 39 <= reset.Length; position++)
        {
            var load = reset[position..];
            if (load is not [0xA9, 0x1A, 0x8D, 0, 0xD0, 0xA9, var bank, 0x8D, 0, 0x80, 0xA0, 0,
                0xB9, 0, >= 0x80 and <= 0x9C and var source, 0x99, 0, 2, 0xB9, 0, _, 0x99, 0, 3,
                0xB9, 0, _, 0x99, 0, 4, 0xB9, 0, _, 0x99, 0, 5, 0xC8, 0xD0, 0xE5, ..] ||
                load[20] != source + 1 || load[26] != source + 2 || load[32] != source + 3)
            {
                continue;
            }
            mapper.Write(0xD000, load[1], 0);
            mapper.Write(0x8000, bank, 1);
            var first = mapper.ProgramOffset((ushort)(source << 8));
            var menu = cartridge.ProgramRom.Span.Slice(first, 1024);
            return Select(menu, load[..10]);
        }
        return [];
    }

    private byte[][] Select(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> registers)
    {
        for (var offset = 0; offset + 17 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA9, _, 0x8D, _, 1, 0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20, 0xA5, _, 0xD0, _, ..])
            {
                continue;
            }
            byte[] setup = [.. registers, .. code[..13]];
            var games = new List<byte[]>();
            var dispatch = code[13..];
            while (games.Count < 32)
            {
                var length = 0;
                if (dispatch is [0xA5 or 0xC9, var index, 0xD0, > 0 and var branch, ..])
                {
                    if (dispatch[0] == 0xC9 && index != games.Count)
                    {
                        return [];
                    }
                    length = branch;
                    dispatch = dispatch[4..];
                }
                if (Launch(dispatch, setup, length) is not { } game)
                {
                    return [];
                }
                games.Add(game);
                if (length == 0)
                {
                    return games.ToArray();
                }
                dispatch = dispatch[length..];
            }
        }
        return [];
    }

    private byte[]? Launch(ReadOnlySpan<byte> dispatch, byte[] setup, int length)
    {
        var group = -1;
        var writes = new List<byte>(setup);
        var offset = 0;
        while (offset < 64 && dispatch[offset..] is [0xA9, var value, 0x8D, _, 1 or 0x80 or 0xC0 or 0xD0, ..])
        {
            var write = dispatch.Slice(offset, 5);
            writes.AddRange(write);
            if (BinaryPrimitives.ReadUInt16LittleEndian(write[3..]) == 0xD003)
            {
                group = value;
                writes[^4] = 1;
            }
            offset += 5;
        }
        if (group is < 0 or > 1 || length > 0 && length != offset + 3 ||
            dispatch[offset..] is not [0x4C, _, >= 0x80, ..])
        {
            return null;
        }
        writes.AddRange(dispatch.Slice(offset, 3));
        var program = new byte[GroupSize * 2];
        byte[] copy = [0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xA2, (byte)(writes.Count - 1),
            0xBD, 0x13, 0xFF, 0x9D, 0, 2, 0xCA, 0x10, 0xF7, 0x4C, 0, 2, .. writes];
        copy.CopyTo(program, GroupSize - 256);
        cartridge.ProgramRom.Span.Slice(group * GroupSize, GroupSize).CopyTo(program.AsSpan(GroupSize));
        var graphics = cartridge.CharacterRom.Span.Slice(group * GroupSize, GroupSize);
        return new GameImage().Create(281, cartridge.VerticalMirroring, program, graphics, 0xFF00);
    }
}
