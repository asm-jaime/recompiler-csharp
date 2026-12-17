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
            var path = Path.Combine(palettes, name + ".txt");
            if (!File.Exists(path))
            {
                File.WriteAllLines(path, lines);
            }
        }
        if (!cartridge.CharacterRom.IsEmpty)
        {
            foreach (var layer in new[] { "shared", "sprites", "backgrounds" })
            {
                var folder = Path.Combine(root, "graphics", layer);
                Directory.CreateDirectory(folder);
                for (var offset = 0; offset < cartridge.CharacterRom.Length; offset += 1024)
                {
                    var pixels = sheet.Unpack(cartridge.CharacterRom.Span.Slice(offset, 1024));
                    var path = Path.Combine(folder, $"chr-{offset / 1024:D3}.png");
                    if (!File.Exists(path))
                    {
                        sheet.Write(path, pixels);
                    }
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
            Layer edits affect drawing only. Edit graphics/shared for both layers and PPU reads.
            Run Game image.nes --pack-cartridge copy.nes to write shared CHR only.
            Shared changes can affect sprite zero timing. Keep layer edits on separate tiles.
            In traced projects graphics/uses.tsv lists sampled nontransparent tile uses.
            VisiblePixels counts sampled pixels left after background and sprite priority.
            Source chr-006+010 means bank 6, hexadecimal byte offset 010 (tile 1).
            Tile is the PPU pattern address divided by 16. Object identifies the sprite slot.
            Remove an edited PNG to undo its changes. Use --original to bypass all edits.

            Palette files use hexadecimal NES colors 00 through 3F. Each row maps
            the original color on the left to replacements for inks 1, 2 and 3.
            For example, 21 = 30 21 21 replaces 21 with 30 only for ink 1.
            The backdrop has one replacement. Each layer has palettes 0 through 3.
            Keep the left side intact. Removing a row or file restores its original values.
            """ + Environment.NewLine);
    }

    public byte[] Pack(string root, byte[] image, CartridgeLayout? layout = null)
    {
        var cartridge = NromCartridge.FromImage(image, layout);
        var result = image.ToArray();
        var shared = LoadSheets(Path.Combine(root, "graphics", "shared"), cartridge, Installed(root));
        shared?.CopyTo(result, (layout?.HeaderSize ?? 16) + cartridge.Trainer.Length + cartridge.ProgramRom.Length);
        return result;
    }

    private Func<string, bool> Installed(string root)
    {
        var manifest = Path.Combine(root, "installed.txt");
        HashSet<string>? installed = null;
        if (File.Exists(manifest))
        {
            installed = File.ReadLines(manifest).ToHashSet();
        }
        return path => File.Exists(path) &&
            (installed is null || installed.Contains(Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')));
    }

    public void Load(string root, DendyConsole console, NromCartridge cartridge)
    {
        var present = Installed(root);
        var shared = LoadSheets(Path.Combine(root, "graphics", "shared"), cartridge, present);
        var sprites = LoadSheets(Path.Combine(root, "graphics", "sprites"), cartridge, present, shared);
        var backgrounds = LoadSheets(Path.Combine(root, "graphics", "backgrounds"), cartridge, present, shared);
        if (shared != null)
        {
            console.DefineCharacters(shared);
        }
        console.Graphics.Sprites = sprites;
        console.Graphics.Backgrounds = backgrounds;
        foreach (var (name, start) in Palettes())
        {
            var path = Path.Combine(root, "palettes", name + ".txt");
            if (present(path))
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

    private byte[]? LoadSheets(string folder, NromCartridge cartridge, Func<string, bool> present, byte[]? shared = null)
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
            for (var tile = 0; tile < 1024; tile += 16)
            {
                var original = cartridge.CharacterRom.Span.Slice(offset + tile, 16);
                var replacement = bank.AsSpan(tile, 16);
                if (replacement.SequenceEqual(original))
                {
                    continue;
                }
                if (shared != null && !shared.AsSpan(offset + tile, 16).SequenceEqual(original))
                {
                    throw new InvalidDataException($"{path} tile {tile / 16} also edited in graphics/shared.");
                }
                layer ??= shared?.ToArray() ?? cartridge.CharacterRom.ToArray();
                replacement.CopyTo(layer.AsSpan(offset + tile));
            }
        }
        return layer;
    }
}
