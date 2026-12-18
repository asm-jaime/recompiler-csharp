using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CursorDirectorySplit(NromCartridge cartridge)
{
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var menu = mapped.Program(mapped.CreateMapper());
        if (menu.Length != 16384)
        {
            return [];
        }
        for (var offset = 0; offset + 34 <= menu.Length; offset++)
        {
            var reads = menu[offset..];
            if (reads is not [0x86, var cursor, 0xA5, var argument, 0x20, _, >= 0xC0, 0xA4, var index,
                0xB9, _, >= 0xC0, 0x85, var mode, 0xB9, _, >= 0xC0, 0x85, var program,
                0xB9, _, >= 0xC0, 0x85, var characters, 0xB9, _, >= 0xC0, 0x85, var high,
                0xB9, _, >= 0xC0, 0x85, var low, ..] || cursor != argument || cursor != index || high != low + 1)
            {
                continue;
            }
            ReadOnlySpan<byte> launch = [0xA5, mode, 0x8D, 0, 0x50, 0xA5, program, 0x8D, 1, 0x50,
                0xA5, characters, 0x8D, 2, 0x50, 0x6C, low, 0];
            if (menu.IndexOf(launch) < 0)
            {
                continue;
            }
            var order = Order(menu, cursor);
            if (order.IsEmpty)
            {
                throw new InvalidDataException("Missing cursor permutation.");
            }
            var games = new List<byte[]>();
            foreach (var choice in order)
            {
                var slot = choice;
                var stores = Settings(menu, Offset(reads[5..]), cursor, ref slot);
                var mapper = mapped.CreateMapper();
                var settings = new byte[5];
                for (var column = 0; column < 5; column++)
                {
                    var address = Offset(reads[(10 + column * 5)..]) + slot;
                    if (address >= menu.Length)
                    {
                        throw new InvalidDataException("Missing cursor setting.");
                    }
                    settings[column] = menu[address];
                    if (column < 3)
                    {
                        mapper.WriteLow((ushort)(0x5000 + column), settings[column]);
                    }
                }
                var entry = (ushort)((settings[3] << 8) | settings[4]);
                var helper = GraphicsHelper(menu, reads[34..], cursor, slot, settings[0]);
                if (helper.Length > 0)
                {
                    games.Add(Banked(mapper, settings, entry, helper));
                    continue;
                }
                var game = mapped.Extract(mapper, entry);
                if (stores.Length > 0)
                {
                    game = new RamLaunch().WithStartup(game, [.. stores, 0x4C, settings[4], settings[3]]);
                }
                games.Add(game);
            }
            return games.ToArray();
        }
        return [];
    }

    private ReadOnlySpan<byte> Order(ReadOnlySpan<byte> menu, byte cursor)
    {
        ReadOnlySpan<byte> best = [];
        for (var offset = 0; offset + 11 <= menu.Length; offset++)
        {
            if (menu[offset..] is not [0xA5, _, 0x38, 0xE5, _, 0xA8, 0xB1, var pointer, 0x85, var target, 0xAA, ..] ||
                target != cursor)
            {
                continue;
            }
            for (var index = 0; index + 8 <= menu.Length; index++)
            {
                if (menu[index..] is not [0xA2, var low, 0x86, var first, 0xA2, >= 0xC0 and var high, 0x86, var second, ..] ||
                    first != pointer || second != pointer + 1)
                {
                    continue;
                }
                var start = ((high - 0xC0) << 8) + low;
                var choices = menu[start..];
                var seen = new HashSet<byte>();
                for (var count = 1; count <= 128 && count * 2 <= choices.Length; count++)
                {
                    if (!seen.Add(choices[count - 1]))
                    {
                        break;
                    }
                    if (count > Math.Max(1, best.Length) && seen.Max() < count && Increasing(choices.Slice(count, count)))
                    {
                        best = choices[..count];
                    }
                }
            }
        }
        return best;
    }

    private bool Increasing(ReadOnlySpan<byte> entries)
    {
        for (var index = 0; index < entries.Length; index++)
        {
            if (entries[index] != index)
            {
                return false;
            }
        }
        return true;
    }

    private byte[] Settings(ReadOnlySpan<byte> menu, int offset, byte cursor, ref byte slot)
    {
        while (menu[offset..] is [0xC9, var original, 0xF0, < 128 and var skip, ..])
        {
            offset += 4;
            if (original != slot)
            {
                continue;
            }
            offset += skip;
            if (offset >= menu.Length)
            {
                throw new InvalidDataException("Invalid cursor settings branch.");
            }
            var start = offset;
            while (menu[offset..] is [0xA9, var value, 0x85 or 0x8D, var target, ..])
            {
                if (menu[offset + 2] == 0x85)
                {
                    if (target == cursor)
                    {
                        slot = value;
                        break;
                    }
                    offset += 4;
                }
                else if (menu[offset..] is [_, _, _, _, < 8, ..])
                {
                    offset += 5;
                }
                else
                {
                    throw new InvalidDataException("Invalid cursor settings address.");
                }
            }
            return menu[start..offset].ToArray();
        }
        return [];
    }

    private byte[] GraphicsHelper(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code, byte cursor, byte slot, byte flags)
    {
        if (code is not [0x20, _, >= 0xC0, ..])
        {
            return [];
        }
        var setup = menu[Offset(code[1..])..];
        if (setup is not [0xA5, var selected, 0xC9, var first, 0xF0, 5, 0xC9, var second, 0xF0, 1, 0x60,
            0x20, _, >= 0xC0, 0xA5, _, 0x8D, _, < 8, 0x60, ..] || selected != cursor || slot != first && slot != second)
        {
            return [];
        }
        var copy = menu[Offset(setup[12..])..];
        if (copy is not [0xA2, _, 0xA0, 0, 0xA9, 0xEA, 0x99, _, < 8, 0xC8, 0xCA, 0xD0, 0xF7 or 0xF9,
            0xA2, > 0 and var size, 0xA0, 0, 0xB9, _, >= 0xC0, 0x99, _, < 8, 0xC8, 0xCA, 0xD0, 0xF6, 0x60, ..])
        {
            throw new InvalidDataException("Unknown graphics helper.");
        }
        var source = Offset(copy[18..]);
        if (source + size > menu.Length)
        {
            throw new InvalidDataException("Truncated graphics helper.");
        }
        var helper = copy[..27].ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(helper.AsSpan(18), 0x7003);
        return [0x4C, (byte)(3 + size), (byte)(0x70 + ((3 + size) >> 8)), .. menu.Slice(source, size),
            .. helper, 0xA9, flags, 0x8D, setup[17], setup[18]];
    }

    private byte[] Banked(CartridgeMapper mapper, byte[] settings, int entry, byte[] helper)
    {
        var start = mapper.CharacterOffset(0) & ~32767;
        if (start < 0 || start + 32768 > cartridge.CharacterRom.Length)
        {
            throw new InvalidDataException("Incomplete switched graphics.");
        }
        var program = new byte[65536];
        mapped.Program(mapper).CopyTo(program);
        var game = new GameImage().Create(314, mapper.Vertical, program,
            cartridge.CharacterRom.Span.Slice(start, 32768), entry);
        settings[1] &= 0xFE;
        return new RamLaunch().WithStartup(game, [.. helper, 0xA9, settings[0], 0x8D, 0, 0x50, 0xA9, settings[1],
            0x8D, 1, 0x50, 0xA9, settings[2], 0x8D, 2, 0x50, 0x4C, settings[4], settings[3]]);
    }

    private int Offset(ReadOnlySpan<byte> address) => BinaryPrimitives.ReadUInt16LittleEndian(address) & 0x3FFF;
}
