using System.Buffers.Binary;
using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed partial class SerialProgramSplit(NromCartridge cartridge)
{
    private const int Page = 16384;
    private ReadOnlySpan<byte> Program => cartridge.ProgramRom.Span;
    private ReadOnlySpan<byte> Characters => cartridge.CharacterRom.Span;

    public byte[][] Extract()
    {
        if (cartridge.MapperNumber == 66)
        {
            return GxRom();
        }
        var games = SerialGames();
        if (cartridge.BatteryBacked)
        {
            foreach (var game in games)
            {
                game[6] |= 2;
            }
        }
        return games;
    }

    private byte[][] SerialGames()
    {
        if (!Characters.IsEmpty)
        {
            if (Program.Length == Page * 8 && Characters.Length is 131072 or 73728 &&
                cartridge.ResetVector is >= 0xC000 and < 0xFFFA)
            {
                var choices = FixedChoices();
                if (choices.Length > 0)
                {
                    return choices;
                }
            }
            return RamWriters();
        }
        if (Program.Length == Page * 32)
        {
            var pair = SerialPair();
            if (pair.Length > 0)
            {
                return pair;
            }
        }
        if (Program.Length == Page * 8)
        {
            var columns = SharedColumns();
            if (columns.Length > 0)
            {
                return columns;
            }
        }
        var serial = Columns();
        if (serial.Length > 0)
        {
            return serial;
        }
        return RowDirectory();
    }

    private byte[][] GxRom()
    {
        if (Program is not [0x78, 0xA9, var bank, 0x8D, _, >= 0x80, 0x4C, 0, 0x80, ..] ||
            Characters.Length < 16384 || Program[Word(Program[4..]) & 32767] != bank)
        {
            return [];
        }
        var selection = new MappedGame(cartridge);
        var mapper = selection.CreateMapper();
        mapper.Write(Word(Program[4..]), bank, 0);
        if (mapper.ProgramOffset(0x8000) == 0)
        {
            return [];
        }
        var menu = selection.Program(mapper);
        for (var position = 0; position + 41 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x60,
                0xBD, _, >= 0x80, 0x9D, _, _, 0x60, 0xA5, _, 0x29, 1, 0xD0, 8,
                0xA2, _, 0x20, 0, _, 0x4C, _, >= 0x80, 0xA2, _, 0x20, 0, _, 0x4C, _, >= 0x80, ..] ||
                Word(code[3..]) != position + 0x800C || Word(code[13..]) != Word(code[16..]) ||
                code[29] != code[7] || code[37] != code[7])
            {
                continue;
            }
            var table = Word(code[13..]);
            if (table + Math.Max(code[26], code[34]) > 65535)
            {
                return [];
            }
            var games = new List<byte[]>();
            foreach (var offset in new[] { 25, 33 })
            {
                var address = table + code[offset + 1];
                var choice = selection.CreateMapper();
                choice.Write((ushort)address, menu[address & 32767], 1);
                games.Add(selection.Extract(choice, Word(code[(offset + 6)..])));
            }
            return games.ToArray();
        }
        return [];
    }

    private byte[][] RamWriters()
    {
        var menu = Program[^Page..];
        for (var position = 0; position + 151 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8, 0xE8, 0xD0, 0xF7, 0x60, ..] ||
                Word(code[3..]) != position + 0xC00C || !Writer(code[12..], 0xE0) ||
                !Writer(code[32..], 0x80) || !Writer(code[52..], 0xA0) || !Writer(code[72..], 0xC0))
            {
                continue;
            }
            var choices = code[92..];
            if (choices is not [0xA5, _, 0xC9, 1, 0xF0, 0x16, 0xC9, 2, 0xF0, 0x24, ..])
            {
                continue;
            }
            var games = new List<byte[]>();
            foreach (var offset in new[] { 10, 28, 46 })
            {
                var action = choices[offset..];
                if (action is not [0xA9, < 4, 0x20, 20, _, ..] || action[4] != code[7])
                {
                    return [];
                }
                var control = action[1];
                action = action[5..];
                var character = 0;
                var fixedPatterns = action is [0xA9, _, 0x20, 40, _, ..] && action[4] == code[7];
                if (fixedPatterns)
                {
                    character = action[1];
                    action = action[5..];
                }
                if (action is not [0xA9, _, 0x20, 0, _, 0x4C, _, >= 0x80, ..] || action[4] != code[7])
                {
                    return [];
                }
                var mapper = Select(control, character, action[1]);
                var entry = Word(action[6..]);
                var selection = new MappedGame(cartridge);
                if (!fixedPatterns && Characters.Length >= 32768 && action[1] == 0)
                {
                    games.Add(new GameImage().Create(1, mapper.Vertical, selection.Program(mapper),
                        Characters[..32768], entry));
                }
                else
                {
                    games.Add(selection.Extract(mapper, entry));
                }
            }
            return games.ToArray();
        }
        return [];
    }

    private byte[][] Columns()
    {
        if (Program.Length != 524288)
        {
            return [];
        }
        var menu = Program.Slice(Page * 15, Page);
        for (var position = 0; position + 76 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA4, _, 0xB9, _, >= 0xC0, 0x85, 10, 0xA9, 0, 0x85, 11, 0xB9, _, _, 0x85,
                12, 0xB9, _, _, 0x0A, 0x85, 13, 0xB9, _, _, 0x85, 14, 0xB9, _, _, 0x85, 15, 0xA9,
                16, ..] || !Writer(code[34..], 0xA0) || code[54..] is not [0xA5, 10, ..] ||
                !Writer(code[56..], 0xE0) || !FinalRegisters(code[76..]))
            {
                continue;
            }
            var table = Word(code[3..]);
            var count = Word(code[12..]) - table;
            if (count is < 2 or > 32 || table + 5 * count > 65536 ||
                Word(code[17..]) != table + 2 * count || Word(code[23..]) != table + 3 * count ||
                Word(code[28..]) != table + 4 * count)
            {
                continue;
            }
            var records = menu[(table & 0x3FFF)..];
            var games = new List<byte[]>();
            for (var index = 0; index < count; index++)
            {
                var column = records[index..];
                var bank = column[2 * count];
                var outer = column[3 * count];
                var control = column[4 * count];
                if (column[0] > 15 || column[count] is not (0x80 or 0xA0) ||
                    bank > 7 || outer is not (0 or 16) || control is not (2 or 3))
                {
                    return [];
                }
                var source = Select(14, 16, column[0]);
                var graphics = source.ProgramOffset((ushort)(column[count] << 8));
                var game = Select(control, outer, bank * 2);
                var program = new MappedGame(cartridge).Program(game);
                var builder = new GameImage();
                var image = builder.Create(0, game.Vertical, program, Program.Slice(graphics, 8192));
                builder.ConfigureInput(image, program);
                games.Add(image);
            }
            return games.ToArray();
        }
        return [];
    }

    private bool FinalRegisters(ReadOnlySpan<byte> code)
    {
        for (var offset = 0; offset < 192 && offset + 69 <= code.Length; offset++)
        {
            var write = code[offset..];
            if (write is [0xA5, 15, ..] && Writer(write[2..], 0x80) &&
                write[22..] is [0xA5, 14, ..] && Writer(write[24..], 0xA0) &&
                write[44..] is [0xA5, 13, ..] && Writer(write[46..], 0xE0) &&
                write[66..] is [0x6C, 0xFC, 0xFF, ..])
            {
                return true;
            }
        }
        return false;
    }

    private byte[][] RowDirectory()
    {
        if (Program.Length != 262144)
        {
            return [];
        }
        var menu = Program.Slice(14 * Page, Page);
        ReadOnlySpan<byte> launch = [0xAD, 0xFC, 7, 0x20, 0x46, 3, 0xAD, 0xFD, 7, 0x20, 0x5A, 3, 0x6C, 0xFE, 7];
        var call = menu.IndexOf(launch);
        if (call < 55 || call + 55 > menu.Length || !Writer(menu[(call + 15)..], 0x80) ||
            !Writer(menu[(call + 35)..], 0xE0) || menu[(call - 36)..] is not [0xAD, 0xF8, 7, 0x29, 15, 9, 16,
                0x20, 0x5A, 3, 0xAD, 0xF8, 7, 0x29, 32, 9, 0x80, ..])
        {
            return [];
        }
        for (var position = 0; position + 23 <= menu.Length; position++)
        {
            var code = menu[position..];
            if (code is not [0xA5, var variable, 0x0A, 0x0A, 0x0A, 0xA8, 0xA2, 0, 0xB9, _, >= 0xC0,
                0xC8, 0x9D, 0xF8, 7, 0xE8, 0xE0, 8, 0xD0, 0xF4, 0x4C, 0, 3, ..])
            {
                continue;
            }
            var previous = Math.Max(0, position - 128);
            var count = RowCount(menu[previous..position], variable);
            var table = Word(code[9..]) & 0x3FFF;
            if (count < 2 || table + 8 * count > menu.Length)
            {
                continue;
            }
            var games = new List<byte[]>();
            for (var index = 0; index < count; index++)
            {
                var row = menu[(table + 8 * index)..];
                if (row is not [_, 255, 255, 255, < 16, _, _, >= 0x80, ..])
                {
                    return [];
                }
                var source = Select(15, 0, row[0] & 15);
                var graphics = source.ProgramOffset((ushort)(0x8000 | ((row[0] & 32) << 8)));
                var game = Select(row[4], 0, row[5]);
                var target = Word(row[6..]);
                var program = new MappedGame(cartridge).Program(game);
                var number = 0;
                if ((row[4] & 12) == 12 && target >= 0xC000 && HasBankWriter(game, target))
                {
                    var countPages = (row[5] & 15) + 1;
                    var size = countPages * Page;
                    if ((countPages & (countPages - 1)) != 0 || !Program.Slice(size - Page, Page).SequenceEqual(Program[^Page..]))
                    {
                        throw new InvalidDataException("Missing fixed bank for the selected program.");
                    }
                    program = Program[..size];
                    number = 1;
                }
                games.Add(new GameImage().Create(number, game.Vertical, program, Program.Slice(graphics, 8192), target));
            }
            return games.ToArray();
        }
        return [];
    }

    private bool HasBankWriter(CartridgeMapper mapper, ushort target)
    {
        var start = Program[mapper.ProgramOffset(target)..];
        for (var offset = 0; offset < 16 && offset + 5 <= start.Length; offset++)
        {
            if (start.Slice(offset, 5) is [0xA9, < 16, 0x20, _, >= 0xC0])
            {
                var address = Word(start[(offset + 3)..]);
                if (address <= 0xFFEC && Writer(Program[mapper.ProgramOffset(address)..], 0xE0))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private int RowCount(ReadOnlySpan<byte> code, byte variable)
    {
        for (var offset = 0; offset + 10 <= code.Length; offset++)
        {
            var compare = code[offset..];
            if (compare is [0xA5, _, 0xC9, >= 2 and <= 32, 0x90, 4, 0xA9, 0, 0x85, _, ..] &&
                compare[1] == variable && compare[9] == variable)
            {
                return compare[3];
            }
        }
        return 0;
    }

    private bool Writer(ReadOnlySpan<byte> code, byte register)
    {
        for (var bit = 0; bit < 5; bit++)
        {
            var write = code[(bit * 4)..];
            if (write is not [0x8D, 0, _, 0x4A or 0x60, ..] || write[2] != register || bit < 4 && write[3] != 0x4A)
            {
                return false;
            }
        }
        return true;
    }

    private CartridgeMapper Select(int control, int character, int program)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        for (var bit = 0; bit < 5; bit++)
        {
            mapper.Write(0x8000, (byte)(control >> bit), 2 * bit);
        }
        for (var bit = 0; bit < 5; bit++)
        {
            mapper.Write(0xA000, (byte)(character >> bit), 10 + 2 * bit);
        }
        for (var bit = 0; bit < 5; bit++)
        {
            mapper.Write(0xE000, (byte)(program >> bit), 20 + 2 * bit);
        }
        return mapper;
    }

    private ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
