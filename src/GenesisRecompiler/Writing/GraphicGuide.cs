using System.Buffers.Binary;
using GenesisRecompiler.Discovery;
using GenesisRecompiler.Host;

namespace GenesisRecompiler.Writing;

internal sealed class GraphicGuide
{
    private readonly Dictionary<uint, string> filesBySite = [];

    public void Locate(Routine routine, string file)
    {
        foreach (var instruction in routine.Instructions)
        {
            filesBySite[instruction.Address] = $"Recompiled/{file} Routine{routine.Entry:X6}";
        }
    }

    private IEnumerable<string> SelectorUses(SpriteLayout layout, byte[] rom, Dictionary<int, List<SpriteLayout>> candidates,
        IEnumerable<GraphicSource> pieces)
    {
        if (layout.Selector is not { Table: >= 0 } selector || selector.Table >= rom.Length)
        {
            yield break;
        }
        var pointers = pieces.Select(piece => piece.Pointer!.Value).ToHashSet();
        var matches = selector.Offsets.ToDictionary(offset => offset, _ => new List<int>());
        for (var index = 0; index < Math.Min(256, rom.Length - selector.Table); index++)
        {
            var first = (int)layout.PointerTable + selector.Stride * rom[selector.Table + index];
            if (selector.Offsets.Any(offset => candidates.GetValueOrDefault(first + selector.Stride * offset)?.Contains(layout) != true))
            {
                break;
            }
            foreach (var offset in selector.Offsets)
            {
                if (pointers.Contains(first + selector.Stride * offset))
                {
                    matches[offset].Add(index);
                }
            }
        }
        foreach (var (offset, indices) in matches)
        {
            if (indices.Count > 0)
            {
                yield return $"  Selector {selector.Table:X6} +{offset} candidates {string.Join(",", indices)} (bound unknown)";
            }
        }
    }

    private string? FrameUses(SpriteLayout layout, byte[] rom)
    {
        if (layout.Flags is not uint flags || flags >= layout.FrameTable || layout.FrameTable > rom.Length)
        {
            return null;
        }
        var length = (int)(layout.FrameTable - flags);
        if (length % 2 != 0 || length > 512 || layout.FrameTable + length > rom.Length)
        {
            return null;
        }
        var frames = new List<string>();
        for (var offset = 0; offset < length; offset += 2)
        {
            var mask = BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan((int)flags + offset));
            var frame = BinaryPrimitives.ReadUInt16BigEndian(rom.AsSpan((int)layout.FrameTable + offset));
            if ((mask & ~0x1800) != 0 || frame >= layout.Count / (layout.Columns * layout.Rows))
            {
                return null;
            }
            var flip = mask switch { 0x800 => "X", 0x1000 => "Y", 0x1800 => "XY", _ => "" };
            frames.Add($"{frame}{flip}");
        }
        return $"  Flags {flags:X6} candidate frames {string.Join(",", frames)} (X horizontal, Y vertical, bound unknown)";
    }

    public IReadOnlyList<string> Write(Dictionary<string, string> files, RoutineMap map, byte[] rom, string outputFolder, string image)
    {
        var transfers = new VideoSourceRecovery().Discover(map, rom).Distinct().ToArray();
        var uses = transfers.SelectMany(transfer => Enumerable.Range(0, transfer.Length / 32)
            .Select(index => (Offset: (int)transfer.Source + index * 32, Transfer: transfer, Index: index)))
            .GroupBy(item => item.Offset).OrderBy(group => group.Key).ToArray();
        var packed = new PackedGraphics().Discover(map, rom).ToArray();
        var entries = transfers.Select(transfer => transfer.Pointer).Concat(packed.Select(source => source.Pointer))
            .OfType<int>().ToHashSet();
        var images = new List<string>();
        var catalog = new List<string>();
        var guide = new List<string>
        {
            $"Genesis source graphics for SHA-1 {image}",
            "Static candidates from decoded port writes. A VRAM transfer alone does not prove the bytes represent art.",
            "Edit one index in an 8 x 8 PNG under resources/graphics/rom. Keep indices 0..15. Grayscale is a preview.",
            "For palettes/*.png edit RGB palette entries using levels 00,22,44,66,88,AA,CC,EE. Keep 16 pixels.",
            "Compressed candidates are indexed by pointers and complete streams. Their role may be unknown.",
            "Keep PNG dimensions, indices and tile order. Growth beyond the original stream is refused.",
            "An inferred layout uses the sprite size and tile step. Matching adjacent entries are candidates only.",
            "The source folder is resources/ in this project or beside the ROM in a release.",
            "Run --pack-cartridge NEW.bin ROM_FILE for a new copy with source edits only. Keep the original for play.",
            "Compare the same --script with --original. Remove the edited PNG to undo. Regeneration preserves PNGs.",
            "Drawing replacements from --extract may hide a source edit. Test with those files removed.",
            ""
        };
        for (var index = 0; index < uses.Length; index++)
        {
            var group = uses[index];
            var start = group.Key;
            var palette = group.First().Transfer.Palette;
            if (group.Any(item => item.Transfer.Palette != palette) || packed.Any(piece => start < piece.Offset + piece.PackedLength && start + 32 > piece.Offset) ||
                start < 0x200 || Enumerable.Range(start, 32).Any(address => map.IsCode((uint)address)) ||
                Enumerable.Range(start - 3, 35).Any(entries.Contains) ||
                index > 0 && uses[index - 1].Key + 32 > start ||
                index + 1 < uses.Length && uses[index + 1].Key < start + 32)
            {
                guide.Add($"Unresolved ROM {start:X6} overlaps reserved bytes, code, pointers or another source.");
                continue;
            }
            var source = new GraphicSource(start, Palette: palette);
            new CartridgeGraphics().Export(rom, Path.Combine(outputFolder, "resources"), source);
            catalog.Add($"new GenesisRecompiler.Host.GraphicSource(0x{start:X6}, Palette: {palette.ToString().ToLowerInvariant()})");
            var path = $"resources/{source.FileName}";
            images.Add(path);
            var format = palette switch { true => "16 colors, one CRAM line", false => "8 x 8  row order, high nibble first" };
            var target = palette switch { true => "CRAM", false => "VRAM" };
            var lines = new List<string> { $"{path}  ROM {start:X6}..{start + 31:X6}  {format}" };
            foreach (var (_, transfer, part) in group)
            {
                var via = transfer.Pointer switch { int entry => $"pointer {entry:X6}", _ => "direct" };
                lines.Add($"  {filesBySite[transfer.Call]} call {transfer.Call:X6} via {via}");
                lines.Add($"  {filesBySite[transfer.Upload]} upload {transfer.Upload:X6} part {part} {target} {transfer.Destination + part * 32:X4}");
            }
            files[Path.ChangeExtension(path, ".txt")] = string.Join(Environment.NewLine, lines);
            guide.AddRange(lines);
        }
        var layouts = new SpriteLayoutRecovery().Discover(map).Distinct().ToArray();
        var byPointer = packed.ToDictionary(piece => piece.Pointer!.Value);
        var candidates = new Dictionary<int, List<SpriteLayout>>();
        foreach (var layout in layouts)
        {
            for (var pointer = (int)layout.PointerTable;
                byPointer.TryGetValue(pointer, out var piece) && piece.Tiles == layout.Count; pointer += 4)
            {
                if (!candidates.TryGetValue(pointer, out var group))
                {
                    group = [];
                    candidates.Add(pointer, group);
                }
                group.Add(layout);
            }
        }
        foreach (var group in packed.GroupBy(piece => piece.Offset).OrderBy(group => group.Key))
        {
            var source = group.First();
            var start = source.Offset;
            var end = start + source.PackedLength;
            if (entries.Any(entry => entry < end && entry + 4 > start) ||
                packed.Any(piece => piece.Offset != start && start < piece.Offset + piece.PackedLength && end > piece.Offset) ||
                uses.Any(item => item.Key < end && item.Key + 32 > start))
            {
                guide.Add($"Unresolved packed ROM {start:X6} overlaps another source or pointer.");
                continue;
            }
            var references = group.SelectMany(piece => candidates.GetValueOrDefault(piece.Pointer!.Value) ?? []).Distinct().ToArray();
            var shapes = references.Select(layout => (layout.Columns, layout.Rows)).Distinct().ToArray();
            var order = "raw tiles in row order";
            if (shapes.Length == 1)
            {
                var (columns, rows) = shapes[0];
                source = source with { Columns = columns, Rows = rows };
                order = $"inferred {columns} x {rows} cells in column order, {source.Tiles / (columns * rows)} frames left to right";
            }
            new CartridgeGraphics().Export(rom, Path.Combine(outputFolder, "resources"), source);
            catalog.Add($"new GenesisRecompiler.Host.GraphicSource(0x{start:X6}, 0x{source.Pointer:X6}, {source.PackedLength}, {source.Tiles}, {source.Columns}, {source.Rows})");
            var path = $"resources/{source.FileName}";
            images.Add(path);
            var lines = new List<string>
            {
                $"{path}  ROM {start:X6}..{end - 1:X6}  {source.Tiles} tiles  {order}  palette unknown"
            };
            lines.AddRange(group.Select(piece => $"  pointer {piece.Pointer:X6}"));
            if (references.Length == 0)
            {
                lines.Add("  Consumer unresolved.");
            }
            foreach (var layout in references)
            {
                lines.Add($"  {filesBySite[layout.Call]} table {layout.PointerTable:X6} buffer call {layout.Call:X6} transfer {layout.Transfer:X6} tile {layout.Tile:X4}");
                lines.AddRange(SelectorUses(layout, rom, candidates, group));
                lines.Add($"  Frame table {layout.FrameTable:X6} sprite store {layout.Store:X6}");
                if (FrameUses(layout, rom) is { } frames)
                {
                    lines.Add(frames);
                }
            }
            files[Path.ChangeExtension(path, ".txt")] = string.Join(Environment.NewLine, lines);
            guide.AddRange(lines);
        }
        files["resources/sources.txt"] = string.Join(Environment.NewLine, guide);
        files["map.txt"] += $"{Environment.NewLine}Open resources/sources.txt for {catalog.Count} editable ROM sources and their callers.";
        files["GraphicCatalog.cs"] = $$"""
            internal sealed class GraphicCatalog
            {
                public GenesisRecompiler.Host.GraphicSource[] Sources => [{{string.Join(",\n        ", catalog)}}];
            }
            """;
        return images;
    }
}
