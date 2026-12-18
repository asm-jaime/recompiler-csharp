namespace NesRecompiler;

internal sealed partial class SerialProgramSplit
{
    private byte[][] SharedColumns()
    {
        for (var offset = 0; offset + 171 <= Program.Length; offset++)
        {
            var code = Program[offset..];
            if (code is not [0x24, _, 0x10, 12, 0xAC, var low, >= 0x60 and < 0x80 and var high, 0xC0, 3,
                0x90, 110, 0xD0, 23, 0x4C, _, _, 0x20, _, _, 0x20, _, _, 0xAC, _, _, 0xA5, _, 0x4A, 0x90, 12,
                0, _, _, 0x20, _, _, 0x20, _, >= 0x80 and < 0xC0, 0x90, _, 0x60, ..] ||
                Word(code[23..]) != Word(code[5..]) || Word(code[20..]) != Word(code[34..]) ||
                Word(code[37..]) != 0x8000 + offset % Page + 149)
            {
                continue;
            }
            if (code[107..] is not [0xC0, 3, 0x90, 10, 0x98, 0x38, 0xE9, 3, 0x8D, _, _, 0x4C, _, _, ..] ||
                code[127..] is not [0xC0, 3, 0xF0, 12, 0xB0, 13, 0x98, 0x18, 0x69, 3, 0x8D, _, _, 0x4C, _, _, ..] ||
                !code.Slice(116, 5).SequenceEqual(code.Slice(138, 5)) ||
                Word(code[116..]) != Word(code[5..]) || Word(code[150..]) != Word(code[5..]) ||
                code[149..] is not [0xAC, _, _, 0xC0, 3, 0x90, 15, 0xF0, 10, 0xC0, 4, 0xF0, 3,
                    0x4C, _, >= 0x80, 0x4C, _, >= 0x80, 0x4C, _, >= 0x80, ..])
            {
                continue;
            }
            var entry = 0x8000 + offset % Page + 30;
            var games = new byte[2][];
            for (var column = 0; column < games.Length; column++)
            {
                var game = new GameImage().Create(1, cartridge.VerticalMirroring, Program, []);
                byte[] start = [0xA0, (byte)(3 * column), 0x8C, low, high, 0x4C, (byte)entry, (byte)(entry >> 8)];
                start.CopyTo(game, offset + 16);
                games[column] = game;
            }
            return games;
        }
        return [];
    }
}
