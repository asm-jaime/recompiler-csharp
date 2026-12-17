namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private sealed class LaunchParameters
    {
        public readonly byte?[] Values = new byte?[256];
        public readonly List<byte> Startup = [];
        public int Graphics = -1;
        public byte? Immediate;
        public byte? Index;
        public byte? InitialX;
        public bool Switched;
        public bool PageLink;
    }

    private byte[][] StudyPrograms()
    {
        var tables = new Dictionary<int, int[]>();
        for (var offset = 0; offset + 16 <= Menu.Length; offset++)
        {
            var code = Menu[offset..];
            if (code is not [0x0A, 0xAA or 0xA8, 0xBD or 0xB9, _, >= 0x80, ..])
            {
                continue;
            }
            var table = SelectionTable(code);
            if (table < 0 || tables.ContainsKey(table))
            {
                continue;
            }
            var entries = Addresses(table);
            if (entries.Length >= 2)
            {
                tables.Add(table, entries);
            }
        }
        foreach (var entries in tables.Values.OrderByDescending(row => row.Length))
        {
            var games = new List<byte[]>();
            var switched = false;
            foreach (var address in entries)
            {
                var launch = new LaunchParameters();
                var game = StudyGame(address, launch);
                if (launch.PageLink)
                {
                    continue;
                }
                if (game.Length == 0)
                {
                    games.Clear();
                    break;
                }
                switched |= launch.Switched;
                games.Add(game);
            }
            if (switched && games.Count > 1)
            {
                return games.ToArray();
            }
        }
        return [];
    }

    private int SelectionTable(ReadOnlySpan<byte> code)
    {
        var start = Word(code[3..]);
        if (code[5..] is [0x85, var pointer, 0xBD or 0xB9, _, _, 0x85, var high, 0x6C, var target, 0, ..] &&
            high == pointer + 1 && target == pointer && Word(code[8..]) == start + 1 && code[7] == code[2])
        {
            return start & 32767;
        }
        if (code[5..] is [0x8D, 0, 0, 0xBD, _, _, 0x8D, 1, 0, 0x6C, 0, 0, ..] &&
            Word(code[9..]) == start + 1)
        {
            return start & 32767;
        }
        if (code[5..] is [0x85, 0, 0x85, 0, 0xBD, _, _, 0x85, 1, 0x85, 1, 0x6C, 0, 0, ..] &&
            Word(code[10..]) == start + 1)
        {
            return start & 32767;
        }
        if (code[5..] is [0x85, 0, 0xBD, _, _, 0x85, 1, 0xA5, _, 0x0A, 0x48, 0xA8, 0xB1, 0, 0x85, 2, 0xC8,
            0xB1, 0, 0x85, 3, 0xA0, 0, 0xB1, 2, 0x99, 0, < 8, 0xC8, 0xD0, 0xF8, ..] &&
            Word(code[8..]) == start - 1 && start is > 0x8000 and < 0xFFFF)
        {
            var position = start & 32767;
            var indirect = (Menu[position - 1] << 8) | Menu[position];
            if (indirect == start + 1)
            {
                return indirect & 32767;
            }
        }
        return -1;
    }

    private int[] Addresses(int table)
    {
        var entries = new List<int>();
        var end = BankSize;
        var position = table;
        while (position + 2 <= end && entries.Count < 64)
        {
            var address = Word(Menu[position..]) - 32768;
            if (address < 0 || address >= 32762 || address == table)
            {
                return [];
            }
            if (address > table)
            {
                end = Math.Min(end, address);
            }
            entries.Add(address);
            position += 2;
        }
        if (position != end)
        {
            return [];
        }
        return entries.ToArray();
    }

    private byte[] StudyGame(int position, LaunchParameters launch)
    {
        for (var step = 0; step < 48 && position is >= 0 and < BankSize; step++)
        {
            var code = Menu[position..];
            if (code is [0xA9, 0, 0x8D, 1, 0x20, 0x8D, 0, 0x20, 0xA0, _, 0x84, _, 0x20, ..])
            {
                launch.PageLink = true;
                return [];
            }
            if (code is [0x78, 0xD8, 0xA9, 16, 0x8D, 0, 0x20, 0xA2, 255, ..])
            {
                launch.InitialX = 255;
                position += 9;
                continue;
            }
            if (code is [0x78, 0xD8, 0xA9, 16, 0x8D, 0, 0x20, 0xA9, _, 0x85, _, 0x4C, ..])
            {
                position += 7;
                continue;
            }
            if (code is [0x78, 0xD8, 0xA2 or 0xA0 or 0xA9, ..])
            {
                return BuildStudy(launch, 0, position + 32768);
            }
            if (code is [0xA9, 0, 0xA2, 0, 0x95, 0, 0xE8, 0xD0, 0xFB, ..])
            {
                position += 9;
            }
            else if (code is [0xA9, 0, 0xAA, 0x95, 0, 0x9D, 0, 2, 0x9D, 0, 3, 0x9D, 0, 4,
                0x9D, 0, 5, 0x9D, 0, 6, 0x9D, 0, 7, 0xE8, 0xD0, 0xE9, ..])
            {
                position += 26;
            }
            else if (code is [0xA9, 0, 0xAA, 0x9D, 0, 0x40, 0xE8, 0xE0, 24, 0x90, 0xF8, ..])
            {
                position += 11;
            }
            else if (code is [0xA9, var value, ..])
            {
                launch.Immediate = value;
                position += 2;
            }
            else if (code is [0xA0, var index, 0xB9, _, >= 0x80, 0x99, _, >= 0x80, ..] &&
                Word(code[3..]) == Word(code[6..]))
            {
                var source = (Word(code[3..]) & 32767) + index;
                if (source >= BankSize || Menu[source] != index)
                {
                    return [];
                }
                return ConflictBank(code[8..], launch, index);
            }
            else if (code is [0x85, var variable, ..] && launch.Immediate is byte zeroPage)
            {
                launch.Values[variable] = zeroPage;
                position += 2;
            }
            else if (code is [0x8D, _, _, ..] && launch.Immediate is byte data)
            {
                SaveParameter(launch, Word(code[1..]), data);
                position += 3;
            }
            else if (code is [0x4C, _, >= 0x80, ..])
            {
                position = Word(code[1..]) & 32767;
            }
            else if (code is [0xD0, var relative, ..] && launch.Immediate is > 0)
            {
                position += 2 + (sbyte)relative;
            }
            else if (code is [0x20, 0, < 8, ..] && launch.Immediate is >= 0x80 and <= 0xE0)
            {
                launch.Graphics = (launch.Immediate.Value & 127) << 8;
                if (code[3..] is [0x4C, _, >= 0x80, ..])
                {
                    return BuildStudy(launch, 0, Word(code[4..]));
                }
                position += 3;
            }
            else if (code is [0x20, _, >= 0x80, ..])
            {
                var routine = Menu[(Word(code[1..]) & 32767)..];
                var body = RamBody(routine, launch);
                if (!body.IsEmpty && !StudyGraphics(body, launch))
                {
                    return [];
                }
                position += 3;
            }
            else if (code is [0xA0, _, 0x20, ..])
            {
                launch.Index = code[1];
                position += 2;
            }
            else if (code is [0xA2, _, 0x9A, ..])
            {
                position += 3;
            }
            else if (code is [0xA2, 0, 0xA9, 0, 0x9D, 0, 1, 0xE8, 0xD0, 0xFA, ..])
            {
                position += 10;
            }
            else
            {
                var body = RamBody(code, launch);
                return TransferredGame(body, launch);
            }
        }
        return [];
    }

    private void SaveParameter(LaunchParameters launch, int address, byte value)
    {
        if (address < 256)
        {
            launch.Values[address] = value;
        }
        else if (address is < 2048 or >= 0x6000 and < 0x8000)
        {
            launch.Startup.AddRange([0xA9, value, 0x8D, (byte)address, (byte)(address >> 8)]);
        }
    }

    private ReadOnlySpan<byte> RamBody(ReadOnlySpan<byte> code, LaunchParameters launch)
    {
        if (code is not ([0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, ..] or
            [0xA0, 0, 0xB9, _, >= 0x80, 0x99, _, < 8, 0xC8, ..]))
        {
            return [];
        }
        var source = Word(code[3..]) & 32767;
        var destination = Word(code[6..]);
        var length = 256;
        var next = code[9..];
        if (next is [0xC0 or 0xE0, > 0, 0x90 or 0xD0, 0xF5, ..])
        {
            length = next[1];
            next = next[4..];
        }
        else if (next is [0xD0, 0xF7, ..])
        {
            next = next[2..];
        }
        else
        {
            return [];
        }
        if (next is [0xA2, 0xFF, ..])
        {
            launch.InitialX = 255;
            next = next[2..];
        }
        if (next is not [0x4C, _, _, ..] || Word(next[1..]) != destination)
        {
            return [];
        }
        return Menu.Slice(source, Math.Min(length, BankSize - source));
    }

    private byte[] TransferredGame(ReadOnlySpan<byte> body, LaunchParameters launch)
    {
        if (body is [0xA9, > 0, 0x8D, 0, 0x80, 0xA9, 0x4C, 0x85, var address, 0xA9, _, 0x85, var stubLow,
            0xA9, >= 0x80, 0x85, var stubHigh, 0x20, _, >= 0x80, 0x20, _, >= 0x80, 0x4C, _, >= 0x80, ..] &&
            stubLow == address + 1 && stubHigh == stubLow + 1)
        {
            launch.Startup.AddRange(body[5..23].ToArray());
            return BuildStudy(launch, body[1], Word(body[24..]));
        }
        if (body is [0xA4, var slot, 0xB9, _, >= 0x80, 0x8D, 0, 0x80, 0x4C, _, >= 0x80, ..] &&
            launch.Values[slot] is byte choice)
        {
            var location = (Word(body[3..]) & 32767) + choice;
            if (location < BankSize)
            {
                launch.Startup.AddRange([0xA9, choice, 0x85, slot]);
                return BuildStudy(launch, Menu[location], Word(body[9..]));
            }
        }
        if (body is not [0xA5 or 0xA4 or 0xA9, _, 0x8C or 0x8D or 0x20, _, _, 0x4C or 0x6C, _, _, ..] ||
            body[2] != 0x20 && body[4] < 0x80)
        {
            return [];
        }
        var selected = launch.Values[body[1]];
        if (body[0] == 0xA9)
        {
            selected = body[1];
        }
        if (selected is not byte bank || bank == 0 || bank >= Banks)
        {
            return [];
        }
        var entry = Word(body[6..]);
        if (body[5] == 0x6C)
        {
            if (entry is >= 0x8000 and < 0xFFFF)
            {
                entry = Word(Program[(bank * BankSize + (entry & 32767))..]);
            }
            else if (entry < 255 && launch.Values[entry] is byte low && launch.Values[entry + 1] is byte high)
            {
                entry = low | (high << 8);
            }
            else
            {
                return [];
            }
        }
        return BuildStudy(launch, bank, entry);
    }

    private byte[] ConflictBank(ReadOnlySpan<byte> code, LaunchParameters launch, byte bank)
    {
        for (var step = 0; step < 16; step++)
        {
            if (code is [0xA9, >= 0x80 and <= 0xE0, 0x20, 0, < 8, 0xA9, 0, 0x99, _, >= 0x80, ..])
            {
                launch.Graphics = bank * BankSize + ((code[1] & 127) << 8);
                code = code[10..];
            }
            else if (code is [0xA0, var index, 0xB9, _, >= 0x80, 0x99, _, >= 0x80, ..] &&
                Word(code[3..]) == Word(code[6..]))
            {
                bank = index;
                code = code[8..];
            }
            else if (code is [0xA9, var value, 0x8D, _, < 8, ..])
            {
                SaveParameter(launch, Word(code[3..]), value);
                code = code[5..];
            }
            else if (code is [0x78, 0xD8, 0xA9, 16, 0x8D, 0, 0x20, 0xA2, 255, ..])
            {
                launch.InitialX = 255;
                code = code[9..];
            }
            else if (code is [0x4C, _, >= 0x80, ..])
            {
                return BuildStudy(launch, bank, Word(code[1..]));
            }
            else if (code is [0x6C, 0xFC, 0xFF, ..] && bank < Banks)
            {
                return BuildStudy(launch, bank, Word(Program[((bank + 1) * BankSize - 4)..]));
            }
            else
            {
                break;
            }
        }
        return [];
    }

    private bool StudyGraphics(ReadOnlySpan<byte> body, LaunchParameters launch)
    {
        for (var index = 0; index + 17 <= body.Length; index++)
        {
            var code = body[index..];
            if (code is [0xA5, var bank, 0x8D, 0, 0x80, 0xA9, 0, 0x8D, 6, 0x20, 0x8D, 6, 0x20,
                0xA2, 32, 0xA0, 0, 0xB1, < 255, 0x8D, 7, 0x20, ..] && launch.Values[bank] is byte selected &&
                launch.Values[code[18]] is byte low && launch.Values[code[18] + 1] is byte high && high >= 128)
            {
                launch.Graphics = selected * BankSize + ((high & 127) << 8) + low;
                return true;
            }
            if (code is [0xA9, 0, 0x85, _, 0xA9, 0x80, 0x85, _, 0xA9, _, 0x8D, _, >= 0x80,
                0xA0, 0, 0xA9, 0, 0x8D, 6, 0x20, 0xA9, 0, 0x8D, 6, 0x20, 0xB1, _, 0x8D, 7, 0x20, ..] &&
                code[3] == code[26] && code[7] == code[3] + 1)
            {
                launch.Graphics = code[9] * BankSize;
                return true;
            }
            if (code is [0x98, 0x0A, 0xA8, 0xB9, _, >= 0x80, 0x85, _, 0xB9, _, >= 0x80, 0xA8, 0x99, 0, 0x80,
                0xA9, 0, 0x8D, 6, 0x20, ..] && launch.Index is byte position)
            {
                var source = (Word(code[9..]) & 32767) + 2 * position;
                if (source + 1 < BankSize && Menu[source + 1] >= 128)
                {
                    launch.Graphics = Menu[source] * BankSize + ((Menu[source + 1] & 127) << 8);
                    return true;
                }
            }
        }
        return false;
    }

    private byte[] BuildStudy(LaunchParameters launch, int bank, int entry)
    {
        if (bank < 0 || bank >= Banks || entry is < 0x8000 or >= 0xFFFA ||
            launch.Graphics + 8192 > Program.Length)
        {
            return [];
        }
        launch.Switched = bank != 0;
        var program = Program.Slice(bank * BankSize, BankSize);
        ReadOnlySpan<byte> graphics = [];
        if (launch.Graphics >= 0)
        {
            graphics = Program.Slice(launch.Graphics, 8192);
        }
        if (launch.InitialX is byte initial && program[entry & 32767] == 0x9A)
        {
            launch.Startup.AddRange([0xA2, initial]);
        }
        var image = StudyImage(program, graphics, bank, entry, launch);
        if (ScansKeyboard(program))
        {
            image[7] |= 8;
            image[10] = 7;
            if (graphics.IsEmpty)
            {
                image[11] = 7;
            }
            image[15] = 0x26;
        }
        if (launch.Startup.Count == 0)
        {
            return image;
        }
        launch.Startup.AddRange([0x4C, (byte)entry, (byte)(entry >> 8)]);
        return new RamLaunch().WithStartup(image, launch.Startup.ToArray());
    }

    private bool ScansKeyboard(ReadOnlySpan<byte> program)
    {
        ReadOnlySpan<byte> lower = [0xA9, 4, 0x8D, 0x16, 0x40];
        ReadOnlySpan<byte> read = [0xAD, 0x17, 0x40, 0x4A, 0x29, 15];
        ReadOnlySpan<byte> upper = [0xA9, 6, 0x8D, 0x16, 0x40];
        ReadOnlySpan<byte> combine = [0xAD, 0x17, 0x40, 0x2A, 0x2A, 0x2A, 0x29, 0xF0];
        for (var offset = 0; offset + 29 <= program.Length; offset++)
        {
            if (program[offset..] is not [0xA9, 5, 0x8D, 0x16, 0x40, ..])
            {
                continue;
            }
            var scan = program.Slice(offset + 5, Math.Min(program.Length - offset - 5, 64));
            var low = scan.IndexOf(lower);
            var lowRead = scan.IndexOf(read);
            var high = scan.IndexOf(upper);
            var highRead = scan.IndexOf(combine);
            if (low >= 0 && lowRead > low && high > lowRead && highRead > high)
            {
                return true;
            }
        }
        return false;
    }
}
