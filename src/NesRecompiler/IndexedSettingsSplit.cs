using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class IndexedSettingsSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;

    private int Offset(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code) & 0x3FFF;

    private byte[] Settings(byte[] game, ReadOnlySpan<byte> setup, ushort target)
    {
        if (setup.IsEmpty)
        {
            return game;
        }
        return new RamLaunch().WithStartup(game, [.. setup, 0x4C, (byte)target, (byte)(target >> 8)]);
    }

    public byte[][] AddressRows()
    {
        ReadOnlySpan<byte> read = [0x85, 1, 0xA2, 0, 0xA0, 0, 0xB1, 0, 0x85, 0x23, 0xC8, 0xB1, 0, 0xC8,
            0x85, 0x24, 5, 0x23, 0xF0, 4, 0xB1, 0, 0x81, 0x23, 0xC8, 0xB1, 0, 0x85, 0x26, 0xC8, 0xB1, 0,
            0x85, 0x27, 0xC8, 0xB1, 0, 0x85, 0x25];
        ReadOnlySpan<byte> jump = [0xA4, 0x25, 0x99, 0, 0x80, 0x6C, 0x26, 0];
        var source = Program.IndexOf(read);
        if (source < 11 || Program.Slice(source - 11, 11) is not [0xA5, 6, 0x18, 0x69, var low, 0x85, 0,
            0xA5, 7, 0x69, var high])
        {
            return new LaunchTableSplit(cartridge).Extract();
        }
        var menu = Program.Slice(source / Page * Page, Page);
        var start = low | (high & 63) << 8;
        if (start < jump.Length || !menu[(start - jump.Length)..].StartsWith(jump))
        {
            throw new InvalidDataException("Missing indirect launch routine.");
        }
        var alternate = source / Page == 1 && Program[..3] is [0x8D, 0x49, 0x80] &&
            menu[..6] is [0x8D, 0x49, 0x80, 0x6C, 0xFC, 0xFF];
        var games = new List<byte[]>();
        for (var row = start; row + 6 <= menu.Length; row += 6)
        {
            var record = menu[row..];
            if (record[1] >= 8 || record[4] < 0x80)
            {
                break;
            }
            var mapper = mapped.CreateMapper();
            if (alternate)
            {
                mapper = new Mapper058(cartridge);
            }
            mapper.Write((ushort)(0x8000 + record[5]), 0, 0);
            var target = BinaryPrimitives.ReadUInt16LittleEndian(record[3..]);
            var game = mapped.Extract(mapper, target);
            if (record[0] != 0 || record[1] != 0)
            {
                game = Settings(game, [0xA9, record[2], 0x8D, record[0], record[1]], target);
            }
            games.Add(game);
        }
        if (games.Count < 2)
        {
            throw new InvalidDataException("Missing address records.");
        }
        return games.ToArray();
    }

    public byte[][] Columns()
    {
        var menu = Program[..Page];
        ReadOnlySpan<byte> select = [0xAA, 0x9D, 0, 0xF0, 0xC9, 1, 0xF0, 0x10];
        var offset = menu.IndexOf(select) - 8;
        if (offset < 0 || offset + 48 > menu.Length || menu.Slice(offset, 8) is not [0x20, _, _, 0xA6, 6, 0xBD, _, _] ||
            menu.Slice(offset + 29, 3) is not [0x6C, 0xFC, 0xFF] || menu[offset + 45] != 0x4C)
        {
            return [];
        }
        var banks = Offset(menu[(offset + 6)..]);
        var routine = Offset(menu[(offset + 1)..]);
        if (menu[routine..] is not [0xA6, 6, 0xBD, _, _, ..])
        {
            throw new InvalidDataException("Missing setting columns.");
        }
        var columns = new List<(int Table, byte[] Stores)>();
        var position = routine + 2;
        while (position + 3 < menu.Length && menu[position] == 0xBD)
        {
            var table = Offset(menu[(position + 1)..]);
            var first = position + 3;
            position = first;
            while (position + 3 <= menu.Length && menu[position] is 0x85 or 0x8D)
            {
                if (menu[position] == 0x8D && menu[position + 2] >= 8)
                {
                    throw new InvalidDataException("Unexpected game setting address.");
                }
                position += menu[position] switch { 0x85 => 2, _ => 3 };
            }
            columns.Add((table, menu[first..position].ToArray()));
        }
        var count = banks - columns[^1].Table;
        if (position >= menu.Length || menu[position] != 0x60 || count is < 2 or > 256 || banks + count > menu.Length ||
            columns.Any(column => column.Table + count > Page || column.Stores.Length == 0))
        {
            throw new InvalidDataException("Invalid game setting columns.");
        }
        var games = new List<byte[]>();
        for (var index = 0; index < count; index++)
        {
            var bank = menu[banks + index];
            var mapper = mapped.CreateMapper();
            mapper.Write((ushort)(0xF000 + bank), bank, 0);
            var entry = BinaryPrimitives.ReadUInt16LittleEndian(Program[mapper.ProgramOffset(0xFFFC)..]);
            if (bank == 1)
            {
                entry = BinaryPrimitives.ReadUInt16LittleEndian(menu[(offset + 46)..]);
            }
            var setup = new List<byte>();
            foreach (var column in columns)
            {
                setup.Add(0xA9);
                setup.Add(menu[column.Table + index]);
                setup.AddRange(column.Stores);
            }
            games.Add(Settings(mapped.Extract(mapper, entry), setup.ToArray(), entry));
        }
        return games.ToArray();
    }


    public byte[][] VectorChoices()
    {
        var menu = Program[..Page];
        var zeroBased = cartridge.MapperNumber == 261;
        for (var offset = 0; offset + 29 <= menu.Length; offset++)
        {
            var read = menu[offset..];
            if (read is not [0xA5, _, 0xAA, 0xBD, _, _, 0x85, var option, 0xBD, _, _, ..])
            {
                continue;
            }
            var lookup = read[11..];
            var firstIndex = 0;
            if (!zeroBased)
            {
                if (lookup is not [0x38, 0xE9, 1, ..])
                {
                    continue;
                }
                lookup = lookup[3..];
                firstIndex = 1;
            }
            if (lookup is not [0x85, var index, 0x0A, 0xAA, 0xBD, _, _, 0x85, 0, 0xE8, 0xBD, _, _, 0x85, 1, 0x6C, 0, 0, ..])
            {
                continue;
            }
            var options = Offset(read[4..]);
            var choices = Offset(read[9..]);
            var handlers = Offset(lookup[5..]);
            var count = choices - options;
            if (count < 2 || count > 256 || choices + count != handlers || handlers != Offset(lookup[11..]))
            {
                throw new InvalidDataException("Invalid game selection columns.");
            }
            var slots = menu[choices..handlers].ToArray().Max() - firstIndex + 1;
            var (end, mask) = SwitchCode(menu, index, zeroBased);
            if (end < 0 || handlers + 2 * slots > menu.Length)
            {
                throw new InvalidDataException("Missing vector launch.");
            }
            var banks = Offset(menu[(end + 18)..]);
            var launcher = Offset(menu[(end + 3)..]);
            if (launcher + 6 > menu.Length || menu.Slice(launcher, 6) is not [0x8D, _, _, 0x6C, 0xFC or 0xFE, 0xFF] ||
                banks + slots * 2 > menu.Length)
            {
                throw new InvalidDataException("Invalid vector launch.");
            }
            var vector = BinaryPrimitives.ReadUInt16LittleEndian(menu[(launcher + 4)..]);
            var start = end;
            for (var slot = 0; slot < slots; slot++)
            {
                start = Math.Min(start, Offset(menu[(handlers + slot * 2)..]));
            }
            var games = new List<byte[]>();
            var seen = new HashSet<(int, int)>();
            for (var item = 0; item < count; item++)
            {
                var slot = menu[choices + item] - firstIndex;
                var setting = menu[options + item];
                if (slot < 0)
                {
                    throw new InvalidDataException("Invalid game selection.");
                }
                if (!seen.Add((slot, setting)))
                {
                    continue;
                }
                var address = BinaryPrimitives.ReadUInt16LittleEndian(menu[(banks + 2 * slot)..]);
                var action = Offset(menu[(handlers + 2 * slot)..]);
                if (action + 3 > end || start >= end)
                {
                    throw new InvalidDataException("Invalid selection handler.");
                }
                var direct = DirectEntry(menu[action..end]);
                var range = (Start: start, End: end);
                if (zeroBased)
                {
                    range = HandlerRange(action, start, end);
                    address |= AddressMask(menu[range.Start..range.End], option, mask, setting);
                }
                if (direct is { } write)
                {
                    address = write.Address;
                }
                var mapper = mapped.CreateMapper();
                mapper.Write(address, 0, 0);
                var entry = direct?.Entry ?? BinaryPrimitives.ReadUInt16LittleEndian(Program[mapper.ProgramOffset(vector)..]);
                var game = mapped.Extract(mapper, entry);
                if (menu[action] != 0x4C || Offset(menu[(action + 1)..]) != end)
                {
                    var setup = Relocate(menu, range.Start, range.End, action, entry, end);
                    setup[1] = setting;
                    setup[3] = option;
                    game = new RamLaunch().WithStartup(game, setup);
                }
                games.Add(game);
            }
            return games.ToArray();
        }
        return [];
    }

    private (ushort Address, ushort Entry)? DirectEntry(ReadOnlySpan<byte> action)
    {
        for (var offset = 0; offset + 9 <= action.Length; offset++)
        {
            if (action[offset] == 0x4C)
            {
                break;
            }
            if (action.Slice(offset, 9) is [0x8D, _, >= 0x80, 0x8D, _, _, 0x4C, _, >= 0x80] &&
                action.Slice(offset + 1, 2).SequenceEqual(action.Slice(offset + 4, 2)))
            {
                return (BinaryPrimitives.ReadUInt16LittleEndian(action[(offset + 1)..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(action[(offset + 7)..]));
            }
        }
        return null;
    }

    private (int Launch, byte Mask) SwitchCode(ReadOnlySpan<byte> menu, byte index, bool zeroBased)
    {
        for (var offset = 0; offset + 30 <= menu.Length; offset++)
        {
            if (menu[offset..] is not [0xA2, 0, 0xBD, _, _, 0x9D, 0, 4, 0xE8, 0xE0, 6, 0xD0, 0xF5, 0xA5,
                var variable, 0x0A, 0xAA, 0xBD, _, _, ..] || variable != index)
            {
                continue;
            }
            var store = menu[(offset + 20)..];
            byte mask = 0;
            if (zeroBased)
            {
                if (store is not [5, _, ..])
                {
                    continue;
                }
                mask = store[1];
                store = store[2..];
            }
            if (store is [0x8D, 1, 4, 0xE8, 0xBD, _, _, 0x8D, 2, 4, ..] &&
                Offset(store[5..]) == Offset(menu[(offset + 18)..]))
            {
                return (offset, mask);
            }
        }
        return (-1, 0);
    }

    private byte[] Relocate(ReadOnlySpan<byte> menu, int start, int end, int action, ushort entry, int launch)
    {
        const int origin = 0x7007;
        var first = origin + action - start;
        var code = menu[start..end].ToArray();
        var decoder = new InstructionDecoder(cartridge);
        ReadOnlySpan<byte> helper = [];
        for (var position = 0; position < code.Length;)
        {
            var instruction = decoder.DecodeCopy((ushort)position, position, code);
            if (instruction is null || instruction.NextAddress > code.Length)
            {
                throw new InvalidDataException("Invalid game setting routine.");
            }
            if (instruction.Opcode is 0x20 or 0x4C)
            {
                if (instruction.Opcode == 0x4C && position >= 6 && DirectEntry(code.AsSpan(position - 6, 9)) != null)
                {
                    position = instruction.NextAddress;
                    continue;
                }
                var target = instruction.Operand & 0x3FFF;
                var relocated = origin + target - start;
                if (target == launch)
                {
                    relocated = origin + code.Length;
                }
                else if (instruction.Opcode == 0x20 && menu[target..] is
                    [0x85, _, 0x18, 0xA9, 0, 0x65, _, 0xCA, 0xD0, 0xFB, 0x60, ..])
                {
                    helper = menu.Slice(target, 11);
                    relocated = origin + code.Length + 3;
                }
                else if (target < start || target > end)
                {
                    throw new InvalidDataException("Settings jump outside the launch code.");
                }
                BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(position + 1), (ushort)relocated);
            }
            position = instruction.NextAddress;
        }
        return [0xA9, 0, 0x85, 0, 0x4C, (byte)first, (byte)(first >> 8), .. code,
            0x4C, (byte)entry, (byte)(entry >> 8), .. helper];
    }
}
