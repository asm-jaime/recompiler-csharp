namespace NesRecompiler;

internal sealed partial class Mmc3PageMenu
{
    private int RealtecCount(ReadOnlySpan<byte> menu)
    {
        if (!new RamPageDirectory().HasLookup(menu, 0xE0))
        {
            return 0;
        }
        for (var offset = 0; offset + 34 <= menu.Length; offset++)
        {
            var code = menu[offset..];
            if (code is not [0xA0, 0, 0xA2, 1, 0x8E, 0, 0x68, 0xAD, _, >= 0xE0, 0x8C, 0, 0x68,
                    0xC9, var pad, 0xD0, 1, 0xC8, 0x98, 0x0A, 0x0A, 0x18, 0x20, _, _, 0xB9, _, _,
                    0x95, 0x3B, 0xCA, 0x88, 0xD0, 0xF7, ..])
            {
                continue;
            }
            var add = Word(code[23..]) - 0x300;
            var bounds = Word(code[26..]) - 0x300 + 1;
            if (add < 0 || add + 6 > menu.Length || menu[add..] is not [0x69, 4, 0xA8, 0xA2, 4, 0x60, ..] ||
                bounds < 0 || bounds + 8 > menu.Length)
            {
                return 0;
            }
            var read = new MappedGame(cartridge).CreateMapper().ProgramOffset(Word(code[8..]));
            if (cartridge.ProgramRom.Span[read] == pad)
            {
                bounds += 4;
            }
            var count = menu[bounds + 1];
            if (count <= 16 && count == menu[bounds] + 1)
            {
                return count;
            }
        }
        return 0;
    }

    private byte[] RealtecBlock(ReadOnlySpan<byte> menu, ReadOnlySpan<byte> code)
    {
        var mapper = new MappedGame(cartridge).CreateMapper();
        if (code is [0xA9, 0, 0x8D, _, 1, 0xA9, var block, 0x8D, var port, 0x68, 0x6C, 0xFC, 0xFF, ..] &&
            (port & 1) != 0 && (block & 0x7E) == 0x1E)
        {
            mapper.WriteLow((ushort)(0x6800 | port), (byte)(block & 0x7F));
            return new Mmc3Game(cartridge).Extract(mapper, null);
        }
        if (code is not [0xA9, _, 0x85, _, 0x4C, var service, 3, ..] ||
            menu[service..] is not [0xA9, 0x80, 0x8D, 1, 0x60, 0x4C, _, >= 0x80, ..])
        {
            return [];
        }
        var target = menu[(service + 5)..(service + 8)];
        var game = new Mmc3Game(cartridge).Extract(mapper, Word(target[1..]));
        return new RamLaunch().WithStartup(game, [.. code[..4], .. target]);
    }
}
