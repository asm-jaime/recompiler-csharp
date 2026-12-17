using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class ResetTableSplit(NromCartridge cartridge)
{
    private const int Size = 32768;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        for (var bank = 0; bank + Size <= program.Length; bank += Size)
        {
            var menu = program.Slice(bank, Size);
            for (var offset = 0; offset + 48 <= Size; offset++)
            {
                var read = menu[offset..];
                if (read is not [0xA9, _, 0x85, _, 0xA9, _, 0x85, _, 0xA9, _, 0x85, _, 0xA5, var cursor, 0x0A, 0xAA,
                    0xBD, _, _, 0x85, var address, 0xBD, _, _, 0x85, var high, 0xA9, _, 0x8D, _, < 8, ..] ||
                    address + 1 != high)
                {
                    continue;
                }
                ReadOnlySpan<byte> reset = [0xA8, 0x91, address, 0xA2, 0xFF, 0x9A, 0x6C, 0xFC, 0xFF];
                if (menu.IndexOf(reset) < 0)
                {
                    continue;
                }
                var table = BinaryPrimitives.ReadUInt16LittleEndian(read[17..]);
                var count = Count(menu, cursor);
                if (table < 0x8000 || table + 1 != BinaryPrimitives.ReadUInt16LittleEndian(read[22..]) ||
                    count < 2 || table + 2 * count > 0x10000)
                {
                    throw new InvalidDataException("Invalid reset selection table.");
                }
                var games = new byte[count][];
                for (var index = 0; index < count; index++)
                {
                    var register = BinaryPrimitives.ReadUInt16LittleEndian(menu[(table - 0x8000 + 2 * index)..]);
                    games[index] = Launch(register, read, index, cursor);
                }
                return games;
            }
        }
        return [];
    }

    private int Count(ReadOnlySpan<byte> menu, byte cursor)
    {
        for (var offset = 0; offset + 8 <= menu.Length; offset++)
        {
            if (menu[offset..] is [0xA5, var load, 0xC9, var maximum, 0xB0, _, 0xE6, var increment, ..] &&
                load == cursor && increment == cursor)
            {
                return maximum + 1;
            }
        }
        return 0;
    }

    private byte[] Launch(ushort register, ReadOnlySpan<byte> read, int index, byte cursor)
    {
        if (register < 0x8000)
        {
            throw new InvalidDataException("Invalid reset bank address.");
        }
        var mapper = mapped.CreateMapper();
        mapper.Write(register, 0, 0);
        var target = BinaryPrimitives.ReadUInt16LittleEndian(cartridge.ProgramRom.Span[mapper.ProgramOffset(0xFFFC)..]);
        var game = mapped.Extract(mapper, target);
        var startup = new List<byte>();
        startup.AddRange(read[..12]);
        startup.AddRange(read.Slice(26, 5));
        var settings = read[31..];
        if (settings is [0xA5, var variable, 0xC9, var first, 0xF0, 4, 0xC9, var second, 0xD0, 5, 0xA9, _,
            0x8D, _, < 8, ..] && variable == cursor)
        {
            if (index == first || index == second)
            {
                startup.AddRange(settings.Slice(10, 5));
            }
            settings = settings[15..];
        }
        if (settings is [0xA5, var selected, ..] && selected == cursor)
        {
            settings = settings[2..];
            while (settings is [0xC9, var slot, 0xF0, < 0x80, ..])
            {
                if (index == slot)
                {
                    var offset = 4 + settings[3];
                    if (offset > settings.Length || settings[offset..] is not
                        [0xA9, _, 0x85, _, 0xA9, _, 0x20, _, _, 0xA9, _, 0x8D, _, < 8, 0x4C, 0, 6, ..])
                    {
                        throw new InvalidDataException("Unknown launch option.");
                    }
                    startup.AddRange(settings.Slice(offset, 4));
                    startup.AddRange(settings.Slice(offset + 9, 5));
                    break;
                }
                settings = settings[4..];
            }
        }
        startup.AddRange([0xA9, 0, 0xA8, 0xA2, 0xFF, 0x9A, 0x4C, (byte)target, (byte)(target >> 8)]);
        return new RamLaunch().WithStartup(game, startup.ToArray());
    }
}
