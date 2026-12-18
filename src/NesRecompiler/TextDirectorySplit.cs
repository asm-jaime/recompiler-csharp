using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class TextDirectorySplit(NromCartridge cartridge)
{
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var page = mapped.Program(mapped.CreateMapper());
        if (page.Length != 16384)
        {
            return [];
        }
        ReadOnlySpan<byte> graphics = [0xA9, 1, 0x8D, 0, 0x60, 0xA5, 8, 0x8D, 1, 0x60, 0xA9, 0, 0x8D, 6, 0x20];
        ReadOnlySpan<byte> text = [0xB1, 0, 0xC9, 0x24, 0xF0, 6, 0x8D, 7, 0x20, 0xC8, 0xD0, 0xF4, 0xC8];
        if (page.IndexOf(text) < 0 || page.IndexOf(graphics) < 0)
        {
            return [];
        }
        for (var offset = 0; offset + 28 <= page.Length; offset++)
        {
            var copy = page[offset..];
            if (copy is not [0x0A, 0xA8, 0xB9, _, >= 0xC0, 0x85, var low, 0xC8, 0xB9, _, >= 0xC0, 0x85, var high,
                0xA5, var size, 0x0A, 0xAA, 0xA0, 0, 0xB1, var pointer, 0x99, 0, < 8, 0xC8, 0xCA, 0xD0, 0xF7, ..] ||
                low != pointer || high != low + 1 || Word(copy[3..]) != Word(copy[9..]))
            {
                continue;
            }
            var count = Count(page, size);
            var table = Word(copy[3..]) - 0xC000;
            if (count < 2 || table + 2 > page.Length)
            {
                throw new InvalidDataException("Missing game text directory.");
            }
            var start = Word(page[table..]) - 0xC000;
            if (start < 0 || start + 2 * count > page.Length)
            {
                throw new InvalidDataException("Invalid game text pointer list.");
            }
            byte[] menu = [.. page, .. page];
            var games = new byte[count][];
            for (var index = 0; index < count; index++)
            {
                var record = Word(page[(start + 2 * index)..]) - 0xC000;
                if (record < 0 || record + 7 > page.Length)
                {
                    throw new InvalidDataException("Invalid game text pointer.");
                }
                var end = page.Slice(record, Math.Min(64, page.Length - record - 6)).IndexOf((byte)0x24);
                if (end < 1)
                {
                    throw new InvalidDataException("Unterminated game label.");
                }
                games[index] = Game(menu, page.Slice(record + end + 1, 6));
            }
            return games;
        }
        return [];
    }

    private int Count(ReadOnlySpan<byte> page, byte size)
    {
        for (var index = 0; index + 7 <= page.Length; index++)
        {
            if (page[index..] is [0xA2, >= 2 and <= 128 and var count, 0xA0, 0, 0x86, var target, 0x60, ..] && target == size)
            {
                return count;
            }
        }
        return 0;
    }

    private byte[] Game(byte[] menu, ReadOnlySpan<byte> record)
    {
        var entry = Word(record[4..]);
        if (entry < 0xC000)
        {
            throw new InvalidDataException("Invalid text directory launch pointer.");
        }
        for (var offset = entry - 0x8000; offset + 13 <= menu.Length && offset < entry - 0x8000 + 64; offset++)
        {
            var select = menu.AsSpan(offset);
            if (select is not [0xA9, var mode, 0x8D, 0, 0x60, 0xA9, var bank, 0x8D, 1, 0x60, ..])
            {
                continue;
            }
            var mapper = mapped.CreateMapper();
            mapper.WriteLow(0x6000, mode);
            mapper.WriteLow(0x6001, bank);
            var jump = 10;
            if (select[10..] is [0x6C, 0xFC, 0xFF, ..])
            {
                var vector = cartridge.ProgramRom.Span.Slice(mapper.ProgramOffset(0xFFFC), 2);
                select[10] = 0x4C;
                vector.CopyTo(select[11..]);
            }
            else
            {
                while (jump < select.Length && jump < 16 && select[jump] != 0x4C)
                {
                    jump++;
                }
            }
            if (jump + 3 > select.Length || select[jump] != 0x4C)
            {
                break;
            }
            var target = Word(select[(jump + 1)..]);
            byte[] game;
            if ((mode & 3) == 2)
            {
                var start = mapper.ProgramOffset(0x8000);
                if (start < 0 || start % 131072 != 0 || start + 131072 > cartridge.ProgramRom.Length)
                {
                    throw new InvalidDataException("Invalid text directory program group.");
                }
                game = new GameImage().Create(2, mapper.Vertical, cartridge.ProgramRom.Span.Slice(start, 131072),
                    [], target, 1);
            }
            else
            {
                var source = mapped.CreateMapper();
                source.WriteLow(0x6000, 1);
                source.WriteLow(0x6001, record[0]);
                var address = Word(record[2..]);
                if (address < 0x8000 || address % 8192 != 0)
                {
                    throw new InvalidDataException("Unaligned text directory graphics.");
                }
                var graphics = cartridge.ProgramRom.Span.Slice(source.ProgramOffset(address), 8192);
                game = new GameImage().Create(0, mapper.Vertical, mapped.Program(mapper), graphics, target);
            }
            if (offset == entry - 0x8000 && jump == 10)
            {
                return game;
            }
            var startup = new StartupRoutine(cartridge, menu).MenuLaunch(menu, entry, offset + jump + 0x8000, -1, []);
            if ((mode & 3) == 1)
            {
                game = PreserveGraphicsBank(game, startup, mapper, mode, bank, target);
            }
            return new RamLaunch().WithStartup(game, startup);
        }
        throw new InvalidDataException("Missing text directory bank switch.");
    }

    private byte[] PreserveGraphicsBank(byte[] game, Span<byte> startup, CartridgeMapper mapper, byte mode, byte bank,
        ushort entry)
    {
        ReadOnlySpan<byte> restore = [0xA9, mode, 0x8D, 0, 0x60, 0xA9, bank, 0x8D, 1, 0x60];
        for (var offset = 0; offset + 23 <= startup.Length; offset++)
        {
            var code = startup[offset..];
            if (code is not [0xA9, 1, 0x8D, 0, 0x60, 0xA9, var page, 0x8D, 1, 0x60, 0x20, _, >= 0x80, ..] ||
                !code[13..].StartsWith(restore))
            {
                continue;
            }
            var source = mapped.CreateMapper();
            source.WriteLow(0x6000, 1);
            source.WriteLow(0x6001, page);
            var combined = new byte[65536];
            mapped.Program(mapper).CopyTo(combined);
            mapped.Program(source).CopyTo(combined.AsSpan(32768));
            code[6] = 2;
            for (var position = 0; position + restore.Length <= startup.Length; position++)
            {
                if (startup[position..].StartsWith(restore))
                {
                    startup[position + 6] = 0;
                }
            }
            return new GameImage().Create(289, mapper.Vertical, combined, [], entry);
        }
        return game;
    }

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
