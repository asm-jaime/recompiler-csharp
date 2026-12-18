namespace NesRecompiler;

internal sealed partial class ProgramTableSplit
{
    private sealed record WaixingGame(int Bank, int? Entry = null, int Vector = 0xFFFC, int Graphics = -1,
        byte[]? Startup = null, bool Horizontal = false, bool Group = false);

    private byte[][] WaixingPrograms()
    {
        var service = -1;
        for (var offset = 0; offset + 16 <= Menu.Length; offset++)
        {
            var code = Menu[offset..];
            if (code is [0x48, 0x29, 0xFC, 0x4A, 0x4A, 0x8D, 2, 0x48, 0x68, _, _, _, 0x8D, 1, 0x48, 0x60, ..]
                && code[9..] is [0x29, 3, 0x0A, ..] or [0x0A, 0x29, 7, ..])
            {
                service = offset;
                break;
            }
        }
        if (service < 0)
        {
            return [];
        }
        for (var index = 0; index + 16 <= Menu.Length; index++)
        {
            var code = Menu[index..];
            if (code is not [0x0A, 0xA8, 0xB9, _, >= 0x80, ..])
            {
                continue;
            }
            var table = SelectionTable(code);
            if (table < 0)
            {
                continue;
            }
            var entries = WaixingAddresses(index, table).Distinct().ToArray();
            if (entries.Length < 2)
            {
                continue;
            }
            var games = FirstWaixingPage();
            var swapped = Transposed(games);
            foreach (var start in entries)
            {
                var game = WaixingHandler(start);
                if (game is null)
                {
                    games.Clear();
                    break;
                }
                games.Add(game);
            }
            if (games.Count > 1)
            {
                return WaixingImages(games, swapped, Menu.Slice(service, 16));
            }
        }
        return [];
    }

    private int[] WaixingAddresses(int index, int table)
    {
        if (index < 7 || Menu[(index - 7)..] is not [0xA6, _, 0xBD, _, >= 0x80, 0x65, _, ..])
        {
            return Addresses(table);
        }
        var offsets = Word(Menu[(index - 4)..]) & 32767;
        var pages = table - offsets - 1;
        if (pages is < 2 or > 8 || Menu[offsets] != 0)
        {
            return [];
        }
        var stride = Menu[offsets + 2];
        var count = stride * pages;
        if (count is < 2 or > 64 || table + count * 2 > Menu.Length)
        {
            return [];
        }
        for (var page = 0; page < pages; page++)
        {
            if (Menu[offsets + 1 + page] != page * stride)
            {
                return [];
            }
        }
        var entries = Addresses(table, table + count * 2);
        if (entries.Length != count)
        {
            return [];
        }
        return entries;
    }

    private List<WaixingGame> FirstWaixingPage()
    {
        if (Banks != 32)
        {
            return [];
        }
        for (var position = 0; position + 11 <= Menu.Length; position++)
        {
            var code = Menu[position..];
            if (code is not [0xA4, var cursor, 0xB9, _, >= 0x80, 0x19, _, >= 0x80, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var banks = Word(code[3..]) & 32767;
            var attributes = Word(code[6..]) & 32767;
            var count = attributes - banks;
            var transfer = Menu[(Word(code[9..]) & 32767)..];
            if (count is < 2 or > 32 || attributes + count > BankSize ||
                transfer is not [0x85, var variable, 0xA0, 0, 0xB9, _, >= 0x80, 0x99, 0, < 8, 0xC8,
                    0xD0, 0xF7, 0x4C, 0, < 8, ..] || transfer[9] != transfer[15] ||
                Menu[(Word(transfer[5..]) & 32767)..] is not [0xA5, var source, 0x20, 0xE8, 1, 0x6C, 0xFE, 0xFF, ..] ||
                source != variable)
            {
                continue;
            }
            var games = new List<WaixingGame>();
            for (var slot = 0; slot < count; slot++)
            {
                games.Add(new WaixingGame(Menu[banks + slot] & 31, Vector: 0xFFFE));
            }
            for (var offset = Math.Max(0, position - 64); offset + 29 <= position; offset++)
            {
                if (Menu[offset..] is [0xA5, var load, 0xC9, var direct, 0xD0, _, 0xA2, 0, 0xBD, _, _, 0x9D, 0, < 8,
                    0xE8, 0xD0, 0xF7, 0x4C, 0, < 8, 0xA4, var read, 0xB9, _, _, 0x20, 0xE8, 1, 0x4C, _, >= 0x80, ..]
                    && load == cursor && read == cursor && direct < count && (Word(Menu[(offset + 23)..]) & 32767) == banks)
                {
                    games[direct] = games[direct] with { Entry = Word(Menu[(offset + 29)..]) };
                }
            }
            return games;
        }
        return [];
    }

    private int WaixingBank(int bank, bool swapped) => swapped switch
    {
        true => ((bank & 3) << 3) | ((bank & 31) >> 2),
        false => bank
    };

    private bool Transposed(List<WaixingGame> games)
    {
        var invalid = false;
        foreach (var game in games)
        {
            if (game.Entry.HasValue)
            {
                continue;
            }
            var vector = game.Vector - 32768;
            if (Word(Program[(WaixingBank(game.Bank, true) * BankSize + vector)..]) is < 0x8000 or >= 0xFFFA)
            {
                return false;
            }
            invalid |= Word(Program[(game.Bank * BankSize + vector)..]) is < 0x8000 or >= 0xFFFA;
        }
        return invalid;
    }

    private byte[][] WaixingImages(List<WaixingGame> games, bool swapped, ReadOnlySpan<byte> service)
    {
        var images = new List<byte[]>();
        foreach (var game in games)
        {
            if (game.Group)
            {
                images.Add(WaixingGroup(game.Bank, swapped));
                continue;
            }
            if (game.Bank < 0 || game.Bank >= Banks)
            {
                return [];
            }
            var program = Program.Slice(WaixingBank(game.Bank, swapped) * BankSize, BankSize);
            var entry = game.Entry ?? Word(program[(game.Vector - 32768)..]);
            if (entry is < 0x8000 or >= 0xFFFA)
            {
                return [];
            }
            ReadOnlySpan<byte> graphics = [];
            if (game.Graphics >= 0)
            {
                var source = WaixingBank(game.Graphics / BankSize, swapped) * BankSize + game.Graphics % BankSize;
                if (source + 8192 > Program.Length)
                {
                    return [];
                }
                graphics = Program.Slice(source, 8192);
            }
            var image = WaixingCompanions(game, entry, swapped, service, graphics);
            if (image.Length == 0)
            {
                image = new GameImage().Create(0, !game.Horizontal, program, graphics, entry);
                new GameImage().ConfigureInput(image, program);
                if (game.Startup is { Length: > 0 } setup)
                {
                    image = new RamLaunch().WithStartup(image, [.. setup, 0x4C, (byte)entry, (byte)(entry >> 8)]);
                }
            }
            if (!images.Any(previous => previous.AsSpan().SequenceEqual(image)))
            {
                images.Add(image);
            }
        }
        return images.ToArray();
    }

    private byte[] WaixingGroup(int group, bool swapped)
    {
        var program = new byte[4 * BankSize];
        for (var index = 0; index < 4; index++)
        {
            var bank = WaixingBank(group * 4 + index, swapped);
            Program.Slice(bank * BankSize, BankSize).CopyTo(program.AsSpan(index * BankSize));
        }
        var entry = Word(program.AsSpan(program.Length - 4));
        var image = new GameImage().Create(178, (group & 1) != 0, program, [], entry);
        new GameImage().ConfigureInput(image, program);
        return new RamLaunch().WithStartup(image, [0xA9, (byte)((group & 3) ^ 1), 0x8D, 0, 0x48, 0x6C, 0xFC, 0xFF]);
    }
}
