using System.Globalization;
using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class GraphicsResources
{
    private readonly TileSheet sheet = new();

    public void Export(string root, NromCartridge cartridge)
    {
        var palettes = Path.Combine(root, "palettes");
        Directory.CreateDirectory(palettes);
        foreach (var (name, start) in Palettes())
        {
            var lines = new List<string>();
            for (var color = 0; color < 64; color++)
            {
                var row = $"{color:X2} = {color:X2}";
                if (start != 0)
                {
                    row += $" {color:X2} {color:X2}";
                }
                lines.Add(row);
            }
            File.WriteAllLines(Path.Combine(palettes, name + ".txt"), lines);
        }
        if (!cartridge.CharacterRom.IsEmpty)
        {
            foreach (var layer in new[] { "sprites", "backgrounds" })
            {
                var folder = Path.Combine(root, "graphics", layer);
                Directory.CreateDirectory(folder);
                for (var offset = 0; offset < cartridge.CharacterRom.Length; offset += 1024)
                {
                    var pixels = sheet.Unpack(cartridge.CharacterRom.Span.Slice(offset, 1024));
                    sheet.Write(Path.Combine(folder, $"chr-{offset / 1024:D3}.png"), pixels);
                }
            }
        }
        File.WriteAllText(Path.Combine(root, "graphics.txt"), """
            Open index.html in your browser. Pick a frame and click a sprite or background.
            The highlighted square and file links identify the editable sheet and palette.
            The replay is a snapshot of the original. Restart the game to see your edits.
            Keep the original image unmodified.

            Each indexed PNG is one physical 1 KiB CHR ROM bank, numbered in decimal.
            Sheets are 64 x 64 pixels with eight tiles across, in row-major order.
            Keep the four palette indices. Index 0 is transparent. Use 1, 2 and 3 for ink.
            The PNG colors are a preview. Save indexed without reordering the colors.
            Edit graphics/sprites or graphics/backgrounds independently. A shared tile
            changes everywhere in that layer. CHR RAM has no fixed ROM sheets.
            Sheet column and row start at zero. Each square is 8 x 8 pixels. For 8 x 16
            sprites, edit the two consecutive tile numbers. The sprite map records flips,
            priority and the first sampled OAM slot. First and last frames are observations,
            not a guarantee that a tile was present throughout that interval.
            Sprite zero timing and PPU register reads use the original graphics.

            Palette files use hexadecimal NES colors 00 through 3F. Each row maps
            the original color on the left to replacements for inks 1, 2 and 3.
            For example, 21 = 30 21 21 replaces 21 with 30 only for ink 1.
            The backdrop has one replacement. Each layer has palettes 0 through 3.
            Keep the left side intact. Removing a row or file restores its original values.
            """ + Environment.NewLine);
    }

    public void Load(string root, DendyConsole console, NromCartridge cartridge)
    {
        var manifest = Path.Combine(root, "installed.txt");
        HashSet<string>? installed = null;
        if (File.Exists(manifest))
        {
            installed = File.ReadLines(manifest).ToHashSet();
        }
        bool Present(string path) => File.Exists(path) &&
            (installed is null || installed.Contains(Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')));

        console.Graphics.Sprites = LoadSheets(Path.Combine(root, "graphics", "sprites"), cartridge, Present);
        console.Graphics.Backgrounds = LoadSheets(Path.Combine(root, "graphics", "backgrounds"), cartridge, Present);
        foreach (var (name, start) in Palettes())
        {
            var path = Path.Combine(root, "palettes", name + ".txt");
            if (Present(path))
            {
                LoadPalette(path, console.Graphics, start);
            }
        }
    }

    private IEnumerable<(string Name, int Slot)> Palettes()
    {
        yield return ("backdrop", 0);
        for (var index = 0; index < 4; index++)
        {
            yield return ($"background-{index}", 1 + index * 4);
            yield return ($"sprite-{index}", 17 + index * 4);
        }
    }

    private void LoadPalette(string path, GraphicsOverrides graphics, int start)
    {
        var seen = new HashSet<byte>();
        var count = start switch { 0 => 1, _ => 3 };
        var number = 0;
        foreach (var line in File.ReadLines(path))
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var error = $"{path} line {number} expects a unique color, = and {count} replacement(s) in 00..3F.";
            if (parts.Length != count + 2 || parts[1] != "=")
            {
                throw new InvalidDataException(error);
            }
            byte Color(string text)
            {
                if (text.Length != 2 || !byte.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color) || color > 63)
                {
                    throw new InvalidDataException(error);
                }
                return color;
            }
            var original = Color(parts[0]);
            if (!seen.Add(original))
            {
                throw new InvalidDataException(error);
            }
            for (var index = 0; index < count; index++)
            {
                graphics.Map(start + index, original, Color(parts[index + 2]));
            }
        }
    }

    private byte[]? LoadSheets(string folder, NromCartridge cartridge, Func<string, bool> present)
    {
        byte[]? layer = null;
        for (var offset = 0; offset < cartridge.CharacterRom.Length; offset += 1024)
        {
            var path = Path.Combine(folder, $"chr-{offset / 1024:D3}.png");
            if (!present(path))
            {
                continue;
            }
            var bank = sheet.Pack(sheet.Read(path));
            if (!bank.AsSpan().SequenceEqual(cartridge.CharacterRom.Span.Slice(offset, 1024)))
            {
                layer ??= cartridge.CharacterRom.ToArray();
                bank.CopyTo(layer, offset);
            }
        }
        return layer;
    }
}
