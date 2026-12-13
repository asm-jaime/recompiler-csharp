using System.Text.Json;
using NesRecompiler.Discovery;
using NesRecompiler.Runtime;

namespace NesRecompiler.Writing;

internal sealed class GraphicsIndex
{
    public string Write(NromCartridge cartridge, ExecutionMap map)
    {
        using var template = typeof(GraphicsIndex).Assembly.GetManifestResourceStream("NesRecompiler.Writing.GraphicsIndex.html")
            ?? throw new InvalidOperationException("Missing graphics index template.");
        using var reader = new StreamReader(template);
        var tiles = map.Tiles.Values.OrderBy(tile => tile.Id).Select(tile => new
        {
            bank = tile.Sample.Offset / 1024,
            tile = tile.Sample.Offset % 1024 / 16,
            layer = tile.Sample.Object switch { -1 => "background", _ => "sprite" },
            palette = tile.Sample.Palette % 4,
            inks = new int[] { tile.Sample.Ink1, tile.Sample.Ink2, tile.Sample.Ink3 },
            first = tile.FirstFrame,
            last = tile.LastFrame,
            flags = tile.Sample.Flags
        });
        var data = new
        {
            sheets = Enumerable.Range(0, cartridge.CharacterRom.Length / 1024).Select(i => $"chr-{i:D3}.png"),
            tiles,
            colors = new DisplayPalette().Colors,
            frames = map.Scenes.Select(pair => new { frame = pair.Key, pixels = pair.Value.Colors, tiles = pair.Value.Tiles })
        };
        return reader.ReadToEnd().Replace("__INDEX__", JsonSerializer.Serialize(data));
    }
}
