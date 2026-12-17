using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class PagedSettingsSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private bool Separate => cartridge.MapperNumber == 236;

    public byte[][] Extract()
    {
        ReadOnlySpan<byte> lookup = [0x95, 0xC4, 0xC8, 0xCA, 0xD0, 0xF7, 0xA5, 0x33, 0x0A, 0x0A, 0x0A, 0xA8,
            0xB1, 0xC5, 0x8D, 1, 4, 0xC8, 0xA9, 0, 0x85, 0xC9, 0x85, 0xCA, 0xB1, 0xC5, 0x85, 0xC9, 0x18,
            0xA2, 3, 6, 0xC9, 0x26, 0xCA, 0xCA, 0xD0, 0xF9, 0x18, 0xA5, 0xC9, 0x69];
        var location = Program.IndexOf(lookup);
        if (location < 10 || location % Page < 10 || location % Page + 51 > Page)
        {
            return [];
        }
        var menu = Program.Slice(location / Page * Page, Page);
        var code = menu[(location % Page - 10)..];
        if (code[53..] is not [0x85, 0, 0xA5, 0xCA, 0x69, _, 0x85, 1, ..])
        {
            return [];
        }
        var records = code[52] | (code[58] & 63) << 8;
        var (directory, stride, bank) = Pages(menu, code);
        var (pages, last) = Count(menu, directory, stride);
        if (pages < 1 || directory + stride * pages + 2 > menu.Length || bank + Page > Program.Length)
        {
            throw new InvalidDataException("Invalid menu page count.");
        }
        var choices = Program.Slice(bank, Page);
        var games = new List<byte[]>();
        var seen = new HashSet<(byte, byte)>();
        for (var page = 1; page <= pages; page++)
        {
            var first = BinaryPrimitives.ReadUInt16BigEndian(menu[(directory + page * stride)..]) & 0x3FFF;
            var count = 20;
            if (page == pages)
            {
                count = last;
            }
            if (first + count * 8 > Page)
            {
                throw new InvalidDataException("Truncated choice page.");
            }
            for (var option = 0; option < count; option++)
            {
                var choice = choices[(first + option * 8)..];
                var id = choice[1];
                var row = records + 8 * id;
                if (id == 0 || row + 8 > menu.Length || menu[row + 7] != id)
                {
                    throw new InvalidDataException("Invalid choice record.");
                }
                var record = menu.Slice(row, 8);
                var setting = choice[0];
                if (record[0] == 0 && record[1] == 0)
                {
                    setting = 0;
                }
                if (seen.Add((id, setting)))
                {
                    games.Add(Launch(menu, record, setting));
                }
            }
        }
        return games.ToArray();
    }

    private (int Directory, int Stride, int Bank) Pages(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        if (code is [0xA5, 0x32, 0x0A, 0x0A, 0xA8, 0xA2, 2, 0xB9, _, _, ..])
        {
            ReadOnlySpan<byte> select = [0x8D, 0, 0x84, 0xAD];
            var position = menu.IndexOf(select);
            if (position < 0 || menu[position..] is not [_, _, _, _, _, _, 0x8D, _, >= 0x80, 0x60, ..])
            {
                throw new InvalidDataException("Missing page selector.");
            }
            var mapper = mapped.CreateMapper();
            mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(menu[(position + 7)..]), 0, 0);
            return (Offset(code[8..]), 4, mapper.ProgramOffset(0x8000));
        }
        if (code is [0x20, _, _, 0xA0, 0, 0xA2, 2, 0xB1, 0x96, 0xEA, ..])
        {
            var setup = menu[Offset(code[1..])..];
            if (Separate && setup is [0xA5, _, 0x85, 0x97, 0xA5, 0x32, 0x0A, 0x26, 0x97, 0x18, 0xEA, 0x69,
                var low, 0x85, 0x96, 0xEA, 0xEA, 0xA5, 0x97, 0xEA, 0xEA, 9, var high, 0x85, 0x97, 0x60, ..])
            {
                return (low | (high & 63) << 8, 2, 7 * Page);
            }
            if (setup is [0xA9, 0, 0x85, 0x97, 0xA5, 0x32, 0x0A, 0x26, 0x97, 0x0A, 0x26, 0x97, 0x69,
                _, 0x85, 0x96, 0xA9, _, 0x65, 0x97, 0x85, 0x97, 0x60, ..])
            {
                ReadOnlySpan<byte> init = [0xA2, 0xFF, 0x9A, 0x8D];
                var position = menu.IndexOf(init);
                if (position >= 0 && position + 6 <= Page)
                {
                    var mapper = mapped.CreateMapper();
                    mapper.Write(BinaryPrimitives.ReadUInt16LittleEndian(menu[(position + 4)..]), 0, 0);
                    return (setup[13] | (setup[17] & 63) << 8, 4, mapper.ProgramOffset(0x8000));
                }
            }
        }
        throw new InvalidDataException("Missing game directory.");
    }

    private int Offset(ReadOnlySpan<byte> code) => BinaryPrimitives.ReadUInt16LittleEndian(code) & 0x3FFF;

    private (int Pages, int Last) Count(ReadOnlySpan<byte> menu, int directory, int stride)
    {
        for (var offset = 0; offset + 11 <= Page; offset++)
        {
            if (menu.Slice(offset, 11) is [0xA9, > 0, 0x85, 0xD2, 0xA9, > 0 and <= 20, 0x85, 0xD3, 0x20, 0x20, _])
            {
                return (menu[offset + 1], menu[offset + 5]);
            }
        }
        if (Separate)
        {
            return ((Page - directory - 2) / stride, 20);
        }
        throw new InvalidDataException("Missing menu dimensions.");
    }


    private byte[] Launch(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> record, byte option)
    {
        var mapper = mapped.CreateMapper();
        if (Separate)
        {
            mapper.Write((ushort)(0xF000 | record[3]), 0, 0);
            mapper.Write((ushort)(0x8000 | record[4]), 0, 1);
        }
        else
        {
            mapper.Write(BinaryPrimitives.ReadUInt16BigEndian(record[3..]), record[2], 0);
        }
        var program = mapped.Program(mapper);
        var target = BinaryPrimitives.ReadUInt16BigEndian(record[5..]);
        byte[] game;
        var lower = mapper.ProgramOffset(0x8000);
        if (record[2] == 0 && lower % (8 * Page) == 0 && mapper.ProgramOffset(0xC000) == lower + 7 * Page)
        {
            game = SwitchedGroup(Program.Slice(lower, 8 * Page), mapper.Vertical, target);
        }
        else
        {
            game = new GameImage().Create(0, mapper.Vertical, program, Graphics(menu, record[2]), target);
        }
        var address = BinaryPrimitives.ReadUInt16BigEndian(record);
        if (address == 0)
        {
            return game;
        }
        var startup = new List<byte>();
        if (address < 2048)
        {
            startup.AddRange([0xA9, option, 0x8D, record[1], record[0]]);
        }
        else
        {
            Setup(menu, address, option, startup);
        }
        if (startup.Count == 0)
        {
            return game;
        }
        startup.AddRange([0x4C, record[6], record[5]]);
        return new RamLaunch().WithStartup(game, startup.ToArray());
    }

    private byte[] SwitchedGroup(ReadOnlySpan<byte> group, bool vertical, ushort entry)
    {
        var game = new GameImage().Create(2, vertical, group, [], entry, 1);
        var upper = game.AsSpan()[^Page..];
        for (var offset = 0; offset + 4 <= upper.Length; offset++)
        {
            var routine = upper[offset..];
            if (Separate && routine is [0x99, 0, 0xF0, 0x60, ..] ||
                !Separate && routine is [0x98, 0x0A, 0x0A, 9, 0, 0xA8, 0x99, _, >= 0x80, 0x60, ..])
            {
                ReadOnlySpan<byte> writeBank = [0x8C, 0, 0x80, 0x60];
                writeBank.CopyTo(routine);
                break;
            }
        }
        return game;
    }

    private ReadOnlySpan<byte> Graphics(ReadOnlySpan<byte> menu, byte selector)
    {
        ReadOnlySpan<byte> unconditional = [0x48, 0xA0, 2, 0xB1, 0, 0xF0, 0, 0xA2, 0, 0x20];
        if (selector == 0 && (!Separate || menu.IndexOf(unconditional) < 0))
        {
            return [];
        }
        var mapper = mapped.CreateMapper();
        var address = ((0xC0 | (selector >> 5)) & 0x8D) << 8 | ((selector & 31) << 2);
        var upper = (selector & 64) != 0;
        if (Separate)
        {
            address = 0xF000 | selector;
            upper = (selector & 128) != 0;
        }
        mapper.Write((ushort)address, 0, 0);
        var source = mapper.ProgramOffset(upper switch { true => 0xA000, false => 0x8000 });
        return Program.Slice(source, 8192);
    }

    private void Setup(ReadOnlySpan<byte> menu, ushort target, byte option, List<byte> startup)
    {
        var code = menu[(target & 0x3FFF)..];
        if (code is [0x8D, _, < 8, 0x4C, _, >= 0xC0, ..])
        {
            startup.AddRange([0xA9, option, 0x8D, code[1], code[2]]);
            code = menu[Offset(code[4..])..];
        }
        if (code is [0x48, 0x29, _, 0x8D, _, < 8, 0x68, 0x4A, 0x4A, 0x4A, 0x4A, 9, _,
            0x8D, _, < 8, 0x8D, _, < 8, ..])
        {
            startup.AddRange([0xA9, option]);
            startup.AddRange(code[..19]);
            return;
        }
        if (code is [0xF0, 3, 0x20, _, >= 0xC0, 0x60, ..])
        {
            if (option == 0)
            {
                return;
            }
            var lookup = menu[Offset(code[3..])..];
            if (lookup is [0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 7, 0xB9, _, _, 0x95, _, 0x88, 0xCA, 0x10, 0xF7, 0x60, ..])
            {
                var source = Offset(lookup[7..]) + (byte)(option << 3) - 7;
                Copy(menu, source, lookup[10], 8, startup);
                return;
            }
        }
        if (code is [0x8D, _, < 8, 0x20, _, >= 0xC0, 0x60, ..])
        {
            startup.AddRange([0xA9, option, 0x8D, code[1], code[2]]);
            var copy = menu[Offset(code[4..])..];
            if (copy is [0xA0, 0, 0xB9, _, _, 0x99, _, < 8, 0xC8, 0xC0, > 0, 0x90, 0xF5, ..])
            {
                Copy(menu, Offset(copy[3..]), Offset(copy[6..]), copy[10], startup);
                return;
            }
        }
        throw new InvalidDataException("Unknown option routine.");
    }

    private void Copy(ReadOnlySpan<byte> menu, int source, int destination, int count, List<byte> startup)
    {
        if (source < 0 || source + count > menu.Length || destination + count > 2048 || count > 96)
        {
            throw new InvalidDataException("Settings copy outside cartridge or RAM.");
        }
        foreach (var value in menu.Slice(source, count))
        {
            startup.AddRange([0xA9, value, 0x8D, (byte)destination, (byte)(destination >> 8)]);
            destination++;
        }
    }
}
