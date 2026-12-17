using System.Buffers.Binary;
using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class DualLatchSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private readonly MappedGame mapped = new(cartridge);

    public byte[][] Extract()
    {
        var program = cartridge.ProgramRom.Span;
        var menu = program[..Page];
        var games = CharacterTables(menu);
        if (games.Length > 0)
        {
            return games;
        }
        games = Handlers(menu);
        if (games.Length > 0)
        {
            return games;
        }
        for (var source = 0; source + Page <= program.Length; source += Page)
        {
            games = Directory(program.Slice(source, Page));
            if (games.Length > 0)
            {
                return games;
            }
        }
        return new LaunchTableSplit(cartridge).Extract();
    }

    private int Offset(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes) & 0x3FFF;

    private CartridgeMapper Switch(byte bank, byte patterns)
    {
        var mapper = mapped.CreateMapper();
        mapper.Write(0x8800, bank, 0);
        mapper.Write(0x8000, patterns, 1);
        return mapper;
    }

    private byte[][] CharacterTables(ReadOnlySpan<byte> menu)
    {
        ReadOnlySpan<byte> load = [0xA9, 0, 0x8D, 0, 0x20, 0x8D, 1, 0x20, 0x85, 0, 0xA9];
        var offset = menu.IndexOf(load);
        while (offset >= 0 && offset + 52 <= menu.Length)
        {
            var code = menu[offset..];
            if (code[11..52] is [< 32, 0x85, 1, 0x20, _, _, 0x20, _, 7, 0xA4, _, 0xB1, _, 0xAA,
                0xBD, var banks, 3, 0x8D, 1, 3, 0xBD, var patterns, 3, 0x8D, 6, 3, 0x8A, 0x0A, 0xAA,
                0xBD, var entries, 3, 0x8D, 11, 3, 0xBD, var high, 3, 0x8D, 12, 3] && high == entries + 1 &&
                patterns > banks && entries > patterns)
            {
                var graphics = cartridge.CharacterRom.Span;
                for (var page = code[11] * 256; page + 256 <= graphics.Length; page += 8192)
                {
                    var table = graphics.Slice(page, 256);
                    if (table[..13] is not [0xA9, _, 0x8D, 0, 0x88, 0xA9, _, 0x8D, 0, 0x80, 0x4C, _, _])
                    {
                        continue;
                    }
                    var games = new List<byte[]>();
                    var count = Math.Min(patterns - banks, entries - patterns);
                    for (var slot = 0; slot < count && table[banks + slot] != 0xFF; slot++)
                    {
                        if (entries + slot * 2 + 2 > table.Length)
                        {
                            throw new InvalidDataException("Truncated entry table in character ROM.");
                        }
                        var mapper = Switch(table[banks + slot], table[patterns + slot]);
                        var target = BinaryPrimitives.ReadUInt16LittleEndian(table[(entries + slot * 2)..]);
                        if (target is > 0 and < 0x8000 && (target & 255) == 0)
                        {
                            var program = mapped.Program(mapper);
                            if (program.Length == Page && program[(target >> 8)..].StartsWith((ReadOnlySpan<byte>)[0x78, 0xD8]))
                            {
                                target = (ushort)(0xC000 | (target >> 8));
                            }
                        }
                        games.Add(WithPatterns(mapper, target));
                    }
                    return Multiple(games);
                }
                throw new InvalidDataException("Missing character ROM launch routine.");
            }
            menu = menu[(offset + load.Length)..];
            offset = menu.IndexOf(load);
        }
        return [];
    }

    private byte[] WithPatterns(CartridgeMapper mapper, ushort entry)
    {
        var program = mapped.Program(mapper);
        for (var offset = 0; offset + 6 <= program.Length; offset++)
        {
            if (program.Slice(offset, 6) is not [0xBD, _, >= 0x80, 0x8D, 0, 0x80])
            {
                continue;
            }
            var table = BinaryPrimitives.ReadUInt16LittleEndian(program[(offset + 1)..]) % program.Length;
            if (table + 4 > program.Length)
            {
                continue;
            }
            var first = program[table];
            if ((first & 3) == 0 && program[table + 1] == first + 1 && program[table + 2] == first + 2 &&
                program[table + 3] == first + 3 && mapper.CharacterOffset(0) % 32768 == 0)
            {
                return mapped.Extract(mapper, entry, 4);
            }
        }
        return mapped.Extract(mapper, entry);
    }

    private void Add(List<byte[]> games, byte[] game)
    {
        if (!games.Any(previous => previous.AsSpan().SequenceEqual(game)))
        {
            games.Add(game);
        }
    }

    private byte[][] Multiple(List<byte[]> games)
    {
        if (games.Count < 2)
        {
            throw new InvalidDataException("Missing game selections.");
        }
        return games.ToArray();
    }

    private byte[][] Handlers(ReadOnlySpan<byte> menu)
    {
        for (var offset = 0; offset + 66 <= menu.Length; offset++)
        {
            var code = menu.Slice(offset, 66);
            if (code is not [0xA5, _, 0xC9, >= 2, 0x90, 5, 0x38, 0xE9, _, 0xD0, _, 0x0A, 0xAA,
                0xBD, _, _, 0x85, 0, 0xBD, _, _, 0x85, 1, 0xA5, _, 0x0A, 0x0A, 0xA8, 0xB1, 0,
                0x8D, 0xF2, 4, 0xC8, 0xB1, 0, 0x8D, 0xF0, 4, 0xC8, 0xB1, 0, 0x8D, 0xF1, 4, 0xC8, 0xB1, 0,
                0x8D, 0xF3, 4, 0xAD, _, _, 0x85, 2, 0xAD, _, _, 0x85, 3, 0xAD, 0xF0, 4, 0x0A, 0xA8] ||
                code[3] != code[8])
            {
                continue;
            }
            var table = Offset(code[14..]);
            var pageCount = code[3];
            var pointer = Offset(code[52..]);
            if (table + 2 * pageCount > menu.Length || pointer + 2 > menu.Length)
            {
                throw new InvalidDataException("Invalid game directory.");
            }
            var handlers = Offset(menu[pointer..]);
            var width = (Offset(menu[(table + 2)..]) - Offset(menu[table..])) / 4;
            if (width is < 1 or > 64)
            {
                throw new InvalidDataException("Invalid game page size.");
            }
            var games = new List<byte[]>();
            var seen = new HashSet<(int, int)>();
            for (var page = 0; page < pageCount; page++)
            {
                var first = Offset(menu[(table + page * 2)..]);
                if (first + width * 4 > menu.Length)
                {
                    throw new InvalidDataException("Truncated game page.");
                }
                for (var slot = 0; slot < width; slot++)
                {
                    var choice = menu.Slice(first + slot * 4, 4);
                    var address = handlers + 2 * choice[1];
                    if (address + 2 > menu.Length)
                    {
                        throw new InvalidDataException("Invalid game handler.");
                    }
                    var start = Offset(menu[address..]);
                    if (start + 3 <= menu.Length && menu[start] == 0x4C)
                    {
                        start = Offset(menu[(start + 1)..]);
                    }
                    var handler = menu.Slice(start, Math.Min(96, menu.Length - start));
                    var option = Setting(handler, choice[2]);
                    if (seen.Add((start, option)) && Launch(handler, option) is { } game)
                    {
                        Add(games, game);
                    }
                }
            }
            return Multiple(games);
        }
        return [];
    }

    private int Setting(ReadOnlySpan<byte> code, byte value)
    {
        if (code.Length >= 11 && code[..11] is [0xA9, 0, 0x8D, 0, 0xA0, 0xAD, 0xF1, 4, 0x8D, _, < 8])
        {
            return value;
        }
        return -1;
    }

    private byte[]? Launch(ReadOnlySpan<byte> code, int option)
    {
        var prefix = new List<byte>();
        if (option >= 0)
        {
            prefix.AddRange([0xA9, (byte)option, 0x8D, code[9], code[10]]);
            ReadOnlySpan<byte> write = [0x8D, 0, 0x88];
            var store = code.IndexOf(write);
            if (store < 2)
            {
                throw new InvalidDataException("Missing latch write after setup.");
            }
            code = code[(store - 2)..];
        }
        if (code is not [0xA9, var bank, 0x8D, 0, 0x88, 0xA9, var patterns, 0x8D, 0, 0x80, ..])
        {
            return null;
        }
        var mapper = Switch(bank, patterns);
        var launch = code[10..].ToArray();
        var decoder = new InstructionDecoder(cartridge);
        for (var position = 0; position + 3 <= launch.Length;)
        {
            var instruction = decoder.DecodeCopy((ushort)position, position, launch);
            if (instruction is null || instruction.NextAddress > launch.Length)
            {
                break;
            }
            if (instruction.Opcode is 0x4C or 0x6C)
            {
                var target = instruction.Operand;
                if (instruction.Opcode == 0x6C)
                {
                    if (target is < 0x8000 or 0xFFFF)
                    {
                        throw new InvalidDataException("Invalid indirect game entry.");
                    }
                    target = BinaryPrimitives.ReadUInt16LittleEndian(cartridge.ProgramRom.Span[mapper.ProgramOffset(target)..]);
                }
                var game = WithPatterns(mapper, target);
                if (prefix.Count == 0)
                {
                    return game;
                }
                prefix.AddRange([0x4C, (byte)target, (byte)(target >> 8)]);
                return new RamLaunch().WithStartup(game, prefix.ToArray());
            }
            if (instruction.Opcode != 0xEA)
            {
                prefix.AddRange(launch.AsSpan(position, instruction.NextAddress - position));
            }
            position = instruction.NextAddress;
        }
        throw new InvalidDataException("Missing launch target.");
    }

    private byte[][] Directory(ReadOnlySpan<byte> menu)
    {
        ReadOnlySpan<byte> pageCode = [0xA5, 0xBA, 0x85, 0x97, 0xA5, 0x32, 0x0A, 0x26, 0x97, 0x18, 0x69];
        ReadOnlySpan<byte> rowCode = [0xA0, 1, 0xB1, 0xC5, 0x85, 0xC9, 0x18, 0xA2, 3, 6, 0xC9, 0x26, 0xCA,
            0xCA, 0xD0, 0xF9, 0x18, 0xA9];
        ReadOnlySpan<byte> switches = [0xAD, 0, 0x60, 0x29, 3, 0x0A, 0x0A, 0x0A, 0xAA, 0x60];
        var pointer = menu.IndexOf(pageCode);
        var row = menu.IndexOf(rowCode);
        var options = menu.IndexOf(switches);
        if (pointer < 0 || pointer + 21 > menu.Length || row < 0 || row + 32 > menu.Length ||
            options < 0 || options + switches.Length + 32 > menu.Length)
        {
            return [];
        }
        var directory = menu[pointer + 11] | (menu[pointer + 15] & 63) << 8;
        var records = menu[row + 18] | (menu[row + 24] & 63) << 8;
        var count = 0;
        for (var mode = 0; mode < 4; mode++)
        {
            var setting = menu[(options + switches.Length + mode * 8)..];
            if (setting[0] == 0 && setting[1] > 0 && setting[2] is > 0 and <= 20)
            {
                count = Math.Max(count, (setting[1] - 1) * 20 + setting[2]);
            }
        }
        if (count < 2 || directory + 2 * ((count + 19) / 20 + 1) > menu.Length)
        {
            throw new InvalidDataException("Invalid game directory length.");
        }
        var games = new List<byte[]>();
        for (var index = 0; index < count; index++)
        {
            var page = BinaryPrimitives.ReadUInt16BigEndian(menu[(directory + 2 * (index / 20 + 1))..]) & 0x3FFF;
            var item = page + 8 * (index % 20);
            if (item + 2 > menu.Length)
            {
                throw new InvalidDataException("Invalid game page offset.");
            }
            var option = menu[item];
            var id = menu[item + 1];
            var offset = records + 8 * id;
            if (offset + 8 > menu.Length || menu[offset + 7] != id)
            {
                throw new InvalidDataException("Invalid game record.");
            }
            var record = menu[offset..];
            var mapper = Switch(record[3], record[4]);
            var game = mapped.Extract(mapper, BinaryPrimitives.ReadUInt16LittleEndian(record[5..]));
            var destination = BinaryPrimitives.ReadUInt16LittleEndian(record);
            if (option != 0 || destination != 0)
            {
                var setup = new List<byte> { 0xA9, option };
                if (destination < 2048)
                {
                    setup.AddRange([0x8D, record[0], record[1]]);
                }
                else
                {
                    var routine = menu[(destination & 0x3FFF)..];
                    if (routine is not [0x8D, _, < 8, 0xA9, _, 0x8D, _, < 8, 0x60, ..])
                    {
                        throw new InvalidDataException("Unsupported selection helper.");
                    }
                    setup.AddRange(routine[..8]);
                }
                setup.AddRange([0x4C, record[5], record[6]]);
                game = new RamLaunch().WithStartup(game, setup.ToArray());
            }
            Add(games, game);
        }
        return Multiple(games);
    }
}
