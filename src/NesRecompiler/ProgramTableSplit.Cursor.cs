namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private byte[][] CursorApplications()
    {
        if (Banks < 3 || Word(Menu[^4..]) != 0x8000 || Menu is not [0x78, 0xD8, ..])
        {
            return [];
        }
        for (var start = 2; start < 128; start++)
        {
            if (Menu[start..] is not [0x20, _, >= 0x80, 0xA9, 16, 0x8D, 0, 0x20, ..])
            {
                continue;
            }
            var installer = Menu[(Word(Menu[(start + 1)..]) - 0x8000)..];
            if (installer.Length < 40 || installer[39] != 0x60 || installer[7] >= 8)
            {
                continue;
            }
            var address = Word(installer[3..]);
            var page = installer[7];
            if (address < 0x8000 || !CopiesRoutine(installer, page, 0, address) ||
                !CopiesRoutine(installer[13..], page, 16, address + 16) ||
                !CopiesRoutine(installer[26..], page, 32, address + 29))
            {
                continue;
            }
            var code = Menu[(address - 0x8000)..];
            if (code is not [0xA9, 16, 0x8D, 0, 0x20, 0xA4, var cursor, 0xB9, _, _, 0x8D, 0, 0x80,
                    0x6C, 0xFC, 0xFF, ..] || Word(code[8..]) != address + 42 ||
                !ReturnsToMenu(code[16..]) || !ReturnsToMenu(code[29..]))
            {
                continue;
            }
            var count = CursorCount(cursor);
            if (count < 2 || code.Length < 42 + count)
            {
                return [];
            }
            var games = new List<byte[]>();
            var builder = new GameImage();
            for (var index = 0; index < count; index++)
            {
                var bank = code[42 + index];
                if (bank == 0 || bank >= Banks)
                {
                    return [];
                }
                var application = Program.Slice(bank * BankSize, BankSize);
                if (!Dispatches(application, page, cursor, index))
                {
                    return [];
                }
                var game = new byte[2 * BankSize];
                Menu.CopyTo(game);
                application.CopyTo(game.AsSpan(BankSize));
                byte[] launch = [0xA9, (byte)index, 0x85, cursor, 0x4C, 0, page];
                launch.CopyTo(game, start + 3);
                var installerStart = address - 0x8000;
                game[installerStart + 42 + index] = 1;
                foreach (var entry in new[] { installerStart + 27, installerStart + 40 })
                {
                    game[entry] = 0;
                    game[entry + 1] = 0x80;
                }
                var image = builder.Create(241, Vertical, game, []);
                builder.ConfigureInput(image, game);
                games.Add(image);
            }
            return games.ToArray();
        }
        return [];
    }

    private bool CopiesRoutine(ReadOnlySpan<byte> code, byte page, int offset, int address) =>
        code is [0xA0, 0, 0xB9, _, _, 0x99, _, _, 0xC8, 0xC0, 16, 0x90, 0xF5, ..] &&
        Word(code[3..]) == address && code[6] == offset && code[7] == page;

    private bool ReturnsToMenu(ReadOnlySpan<byte> code) =>
        code is [0xA9, 16, 0x8D, 0, 0x20, 0xA9, 0, 0x8D, 0, 0x80, 0x4C, _, >= 0x80, ..];

    private int CursorCount(byte cursor)
    {
        for (var index = 0; index + 14 <= Menu.Length; index++)
        {
            var code = Menu[index..];
            if (code is [0xA5, _, 0xC9, var maximum, 0x90, 6, 0xA9, 0, 0x85, _, 0xF0, 2, 0xE6, _, ..] &&
                code[1] == cursor && code[9] == cursor && code[13] == cursor)
            {
                return maximum + 1;
            }
        }
        return 0;
    }

    private bool Dispatches(ReadOnlySpan<byte> program, byte page, byte cursor, int choice)
    {
        if (Word(program[^4..]) != 0x8000 || program[0] != 0xA5 || program[1] != cursor)
        {
            return false;
        }
        var exit = program[..128].IndexOf((ReadOnlySpan<byte>)[0x4C, 16, page, 0x78, 0xD8]);
        for (var offset = 2; offset < exit;)
        {
            var current = 0;
            if (program[offset] == 0xC9)
            {
                current = program[offset + 1];
                offset += 2;
            }
            if (program[offset..] is [0xF0, var distance, ..] && offset + 2 + distance == exit + 3)
            {
                offset += 2;
            }
            else if (program[offset..] is [0xD0, 3, 0x4C, _, >= 0x80, ..])
            {
                offset += 5;
            }
            else
            {
                return false;
            }
            if (current == choice)
            {
                return true;
            }
        }
        return false;
    }
}
