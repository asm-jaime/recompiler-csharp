using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class GraphicsTableSplit(NromCartridge cartridge, int availableProgram = int.MaxValue)
{
    private ReadOnlySpan<byte> Menu => cartridge.ProgramRom.Span[..32768];

    public byte[][] Extract()
    {
        var program = -1;
        var graphics = -1;
        var setup = -1;
        var cursor = -1;
        byte? stackPointer = null;
        var direct = false;
        var menu = Menu;
        for (var offset = 2; offset + 24 <= menu.Length; offset++)
        {
            var lookup = menu[offset..];
            if (lookup is not [0x0A, 0xAA, 0xBD, _, >= 0x80, 0x85, 0, 0xBD, _, >= 0x80, 0x85, 1, ..] ||
                Word(lookup[8..]) != Word(lookup[3..]) + 1)
            {
                continue;
            }
            var table = Word(lookup[3..]) - 0x8000;
            var body = lookup[12..];
            var operand = offset - 1;
            if (offset >= 6 && menu.Slice(offset - 6, 6) is [0xA5, _, 0xC9, _, 0xB0, 15] &&
                body is [0x4C, _, >= 0x80, 0xA5, _, 0x38, 0xE9, _, 0x0A, 0xAA, 0xBD, _, _, 0x85, 0,
                    0xBD, _, _, 0x85, 1, ..])
            {
                operand = offset - 5;
                if (body[4] != menu[operand] || Word(body[11..]) != 0x8000 + table + body[7] * 2)
                {
                    continue;
                }
                body = body[20..];
            }
            if (menu[operand - 1] != 0xA5 || cursor >= 0 && menu[operand] != cursor)
            {
                continue;
            }
            if (body is [0xA0, 0, 0xB1, 0, 0x99, var low, 4, 0xC8, 0xC0, 16, 0xD0, 0xF6, ..])
            {
                if (low == 0)
                {
                    program = table;
                    cursor = menu[operand];
                    stackPointer = DispatchStack(operand - 1);
                }
                else if (low == 0x30)
                {
                    graphics = table;
                }
            }
            if (body is [0xA2, 0, 0x8A, 0x9D, 0, 0x40, 0xE8, 0xE0, _, 0xD0, 0xF8, 0x6C, 0, 0, 0x4C, 0, 4, ..]
                or [0x20, _, >= 0x80, 0x6C, 0, 0, 0x4C, 0, 4, ..])
            {
                setup = table;
            }
        }
        if (program < 0 || setup < 0)
        {
            if (availableProgram < cartridge.ProgramRom.Length)
            {
                return [];
            }
            var keyboard = new KeyboardLaunch(cartridge);
            var digits = keyboard.Numeric();
            if (digits.Length > 0 || keyboard.HasSelection)
            {
                return digits;
            }
            return new CopiedApplications(cartridge).Extract();
        }
        if (graphics < 0)
        {
            graphics = DirectGraphics(cursor);
            direct = true;
        }
        var count = Count(program);
        if (count != Count(setup) || !direct && count != Count(graphics) || graphics + count > menu.Length)
        {
            throw new InvalidDataException("Mismatched game table sizes.");
        }
        var games = new List<byte[]>();
        var transfers = new GraphicsTransfers(cartridge, cursor, availableProgram);
        for (var index = 0; index < count; index++)
        {
            var entry = Pointer(program, index);
            var startup = Pointer(setup, index);
            var bank = menu[graphics + index];
            if (!direct)
            {
                bank = GraphicsBank(Pointer(graphics, index));
            }
            var characters = transfers.Select(index, bank);
            if (characters is null)
            {
                continue;
            }
            var game = Game(entry, startup, characters, (byte)cursor, (byte)index, stackPointer);
            if (game is not null && !games.Any(previous => previous.AsSpan().SequenceEqual(game)))
            {
                games.Add(game);
            }
        }
        return games.ToArray();
    }

    private byte? DispatchStack(int selector)
    {
        byte? stack = null;
        for (var position = 0; position + 6 <= Menu.Length; position++)
        {
            var code = Menu[position..];
            if (code is [0xA2, var value, 0x9A, 0x4C, ..] && Word(code[4..]) == 0x8000 + selector)
            {
                if (stack.HasValue && stack != value)
                {
                    return null;
                }
                stack = value;
            }
        }
        return stack;
    }

    private int DirectGraphics(int cursor)
    {
        for (var position = 0; position + 21 <= Menu.Length; position++)
        {
            var code = Menu[position..];
            if (code is [0xA9, 0xA9, 0x8D, 0x30, 4, 0xA6, var index, 0xBD, _, >= 0x80, 0xC9, 0x60,
                0xF0, _, 0x8D, 0x31, 4, 0xA9, 0x8D, 0x8D, 0x32, 4, 0xA9, 2, 0x8D, 0x33, 4,
                0xA9, 0x80, 0x8D, 0x34, 4, ..] && index == cursor)
            {
                return Word(code[8..]) - 0x8000;
            }
        }
        throw new InvalidDataException("Missing graphics table.");
    }

    private byte GraphicsBank(int offset) => Menu[offset..] switch
    {
        [0xA9, var bank, 0x8D, 2, 0x80, 0x4C, _, 4, ..] => bank,
        [0x4C, _, >= 0x80, ..] => 0x60,
        _ => throw new InvalidDataException("Invalid graphics bank selection.")
    };

    private int Count(int table)
    {
        if (table + 2 > Menu.Length)
        {
            throw new InvalidDataException("Truncated game table.");
        }
        var bytes = Pointer(table, 0) - table;
        if (bytes is < 4 or > 512 || (bytes & 1) != 0)
        {
            throw new InvalidDataException("Invalid game table size.");
        }
        return bytes / 2;
    }

    private int Pointer(int table, int index)
    {
        var pointer = Word(Menu[(table + index * 2)..]);
        if (pointer < 0x8000)
        {
            throw new InvalidDataException("Game pointer outside menu.");
        }
        return pointer - 0x8000;
    }

    private byte[]? Game(int offset, int setup, byte[] characters, byte cursor, byte index, byte? stackPointer)
    {
        var record = Menu[offset..];
        if (record is not [0xA9, var value, 0x8D, 0 or 1 or 3, 0x80, 0x4C, _, >= 0x80, ..])
        {
            throw new InvalidDataException("Invalid program bank selection.");
        }
        var mapped = new MappedGame(cartridge);
        var mapper = mapped.CreateMapper();
        mapper.Write(Word(record[3..]), value, 0);
        if (mapper.ProgramOffset(0x8000) + 16384 > availableProgram ||
            mapper.ProgramOffset(0xC000) + 16384 > availableProgram)
        {
            return null;
        }
        var entry = Word(record[6..]);
        var startup = new StartupRoutine(cartridge).Relocate(setup, cursor, index, record[..8], stackPointer);
        byte[] game;
        if (record[3] == 1)
        {
            var first = mapper.ProgramOffset(0x8000) & ~0x1FFFF;
            if (first + 131072 > cartridge.ProgramRom.Length || mapper.ProgramOffset(0xC000) != first + 114688)
            {
                throw new InvalidDataException("Incomplete switchable program group.");
            }
            game = new GameImage().Create(2, mapper.Vertical, cartridge.ProgramRom.Span.Slice(first, 131072),
                characters, entry, 1);
        }
        else
        {
            var selected = mapped.Extract(mapper, entry);
            game = new GameImage().Create(0, mapper.Vertical, selected.AsSpan(16), characters, entry);
        }
        return new RamLaunch().WithStartup(game, startup);
    }

    private ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
