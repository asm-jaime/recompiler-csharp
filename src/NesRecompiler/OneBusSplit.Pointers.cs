namespace NesRecompiler;

internal sealed partial class OneBusSplit
{
    private byte[][] Pointers(ReadOnlySpan<byte> program, ReadOnlySpan<byte> menu, int count)
    {
        if (menu is not [0x48, 0xA2, 0, 0xBD, _, >= 0x80 and < 0xC0, 0x9D, 0xBC, 1, 0xE8, 0xE0, 53, 0x90, 0xF5,
            0x68, 0x0A, 0xAA, 0xBD, _, >= 0x80 and < 0xC0, 0x8D, 0xBD, 1, 0xBD, _, _, 0x8D, 0xBE, 1, ..] ||
            Word(menu[18..]) + 1 != Word(menu[24..]) || count > 128)
        {
            return [];
        }
        var source = Word(menu[4..]) - 0x8000;
        ReadOnlySpan<byte> transfer = [0xBD, 0, 2, 0x60, 0xA9, 0, 0xA2, 0, 0x20, 0, 0,
            0xA2, 0, 0x8E, 0x18, 0x20, 0xA2, 0, 0x8E, 0x1A, 0x20, 0xA2, 0, 0x8E, 6, 0x41,
            0xA2, 0, 0x8E, 10, 0x41, 0xA2, 0, 0x8E, 0, 0x41, 0xA2, 0, 0x8E, 11, 0x41,
            0xA2, 0, 0x8E, 7, 0x41, 0xE8, 0x8E, 8, 0x41, 0x6C, 0xFC, 0xFF];
        var table = Word(menu[18..]) - 0x8000;
        var end = table + count * 2;
        if (end > menu.Length || !menu[source..].StartsWith(transfer) || Word(menu[table..]) != end + 0x8000)
        {
            return [];
        }
        var games = new List<byte[]>();
        for (var offset = table; offset < end; offset += 2)
        {
            var pointer = Word(menu[offset..]) - 0x8000;
            if (pointer < end || pointer + 8 > menu.Length)
            {
                return [];
            }
            var row = menu.Slice(pointer, 8);
            var registers = new Registers(row[0], row[1], row[2], row[3], row[4], row[5]);
            var startup = PointerService(menu, Word(row[6..]) - 0x8000);
            if (startup is null)
            {
                return [];
            }
            var game = Game(program, registers, startup);
            if (game.Length == 0)
            {
                return [];
            }
            games.Add(game);
        }
        return Unique(games);
    }

    private Startup? PointerService(ReadOnlySpan<byte> menu, int pointer)
    {
        if (pointer < 0 || pointer >= menu.Length)
        {
            return null;
        }
        var code = menu[pointer..];
        if (code[0] == 0x60 || code is [0xA0, 8, 0xA9, 1, 0x8D, 0x16, 0x40, 0xA9, 0, 0x8D, 0x16, 0x40, ..])
        {
            return new Startup([], []);
        }
        if (code is not [0xA2, 0, 0xBD, _, >= 0x80, 0x9D, _, < 8, 0xE8, 0xE0, > 0 and var length, 0x90, 0xF5, 0x60, ..])
        {
            return null;
        }
        var source = Word(code[3..]) - 0x8000;
        var destination = Word(code[6..]);
        if (source + length > menu.Length || destination + length > 2048 || menu[source + length - 1] != 0x60)
        {
            return null;
        }
        return Copy(menu.Slice(source, length).ToArray(), destination);
    }
}
