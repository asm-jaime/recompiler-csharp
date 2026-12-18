using System.Buffers.Binary;

namespace NesRecompiler;

internal sealed class DoctorDirectory
{
    private const int Page = 16384;
    private const int Pattern = 8192;
    private const int Origin = 16 + 512;
    private sealed record Game(int Mapper, bool Vertical, int Program, int Graphics);

    public byte[][] Extract(ReadOnlySpan<byte> image)
    {
        if (image.Length < Origin || image.Length != Origin + image[4] * Page + image[5] * Pattern ||
            image[16] is 0 or >= 32 || image[17] != 0xE0)
        {
            return [];
        }
        var count = image[16] + 1;
        var table = image.Slice(16 + 0x44, 4 * count);
        var games = new List<Game>();
        var program = 0;
        var graphics = 0;
        for (var index = 0; index < count; index++)
        {
            var row = table.Slice(4 * index, 4);
            if (row[2] != ((program / Page - 1) & 31) || row[3] != graphics / Pattern)
            {
                return [];
            }
            var game = row switch
            {
                [0 or 1, 0, _, _] => new Game(0, row[0] == 0, Page, Pattern),
                [0x10 or 0x11, 0, _, _] => new Game(0, row[0] == 0x10, 2 * Page, Pattern),
                [0x10 or 0x11, 1 or 3, _, _] => new Game(3, row[0] == 0x10, 2 * Page, (1 + row[1]) * Pattern),
                [0x80 or 0x81, 0xE0, _, _] => new Game(2, row[0] == 0x80, 8 * Page, 0),
                _ => null
            };
            if (game is null)
            {
                return [];
            }
            program += game.Program;
            graphics += game.Graphics;
            games.Add(game);
        }
        if (program + graphics != image.Length - Origin || program > 32 * Page)
        {
            return [];
        }
        var builder = new GameImage();
        var result = new List<byte[]>();
        var source = image[Origin..];
        var patterns = source[program..];
        foreach (var game in games)
        {
            var data = source[..game.Program];
            var entry = BinaryPrimitives.ReadUInt16LittleEndian(data[^4..]);
            if (entry is < 0x8000 or >= 0xFFFA)
            {
                return [];
            }
            result.Add(builder.Create(game.Mapper, game.Vertical, data, patterns[..game.Graphics]));
            source = source[game.Program..];
            patterns = patterns[game.Graphics..];
        }
        return result.ToArray();
    }
}
