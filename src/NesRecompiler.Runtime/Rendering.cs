namespace NesRecompiler.Runtime;

public readonly record struct TileSample(int Offset, int Pattern, int Palette, byte Ink1, byte Ink2, byte Ink3,
    int X, int Y, int Object, byte Flags, int Left = 0, int Top = 0, int Rows = 1);

internal sealed partial class PictureUnit
{
    public Action<TileSample>? Sampled { get; set; }
    public GraphicsOverrides Graphics { get; } = new();
    private readonly int[] backgroundTables = new int[33];
    private readonly PatternFetch[] backgroundPatterns = new PatternFetch[33];
    private readonly BackgroundFetch[] splitTiles = new BackgroundFetch[33];
    private bool splitBackground;
    private int? pendingRow;
    private int fetchedColumns;
    private readonly Prefetch[] prefetch = new Prefetch[2];
    private int skippedPrefetchColumns;

    private struct Prefetch
    {
        public bool MissingName;
        public bool MissingAttribute;
        public int MissingPlanes;
    }

    private readonly record struct BackgroundFetch(int Name, int Attribute, int Row);
    private readonly record struct PatternFetch(int Address, int Low, int High);

    private readonly int[] spriteRow = new int[8];
    private readonly SpriteFetch[] spriteFetches = new SpriteFetch[8];
    private int evaluationStart;
    private bool spriteOverflow;
    private bool fetchingSprite;
    private bool interruptedSprites;
    private int spriteCount;

    private struct SpriteFetch
    {
        public PatternFetch Pattern;
        public int Row;
        public int Height;
        public bool Flipped;
        public byte OriginalLow;
        public byte OriginalHigh;
        public byte Low;
        public byte High;

        public readonly int Color(int column, bool original)
        {
            if (!Flipped)
            {
                column ^= 7;
            }
            if (original)
            {
                return ((OriginalLow >> column) & 1) | (((OriginalHigh >> column) & 1) << 1);
            }
            return ((Low >> column) & 1) | (((High >> column) & 1) << 1);
        }
    }

    private bool spritesVisible;
    private int spriteTables;
    private int lastVisibleSpriteTables;
    private int SpriteHeight => (control & 0x20) switch
    {
        0 => 8,
        _ => 16
    };

    private void RenderDot(bool addressLoaded)
    {
        if (dot == 256 && (mask & 0x18) == 0 && pendingRow is int nextRow)
        {
            address = nextRow;
        }
        if (dot == 63)
        {
            evaluationStart = (spriteAddress + 3) & ~3;
        }
        if (dot is >= 255 and <= 317 && (dot & 7) is 7 or 3 or 5 && line < 239)
        {
            FetchSprite();
        }
        if (dot == 257)
        {
            splitBackground = false;
            pendingRow = null;
            skippedPrefetchColumns = 0;
        }
        if (dot is >= 319 and <= 335 && (dot & 1) != 0)
        {
            TrackPrefetch();
        }
        if (dot == 340 && (mask & 0x18) == 0)
        {
            Array.Clear(prefetch);
            skippedPrefetchColumns = 0;
        }
        if ((dot & 7) is 5 or 7)
        {
            if (dot is >= 325 and <= 335)
            {
                FetchBackgroundPattern((dot - 325) / 8);
            }
            else if (dot <= 247)
            {
                FetchBackgroundPattern(2 + dot / 8);
            }
        }
        if (line < 240 && dot is >= 1 and <= 256)
        {
            if (dot == 1)
            {
                if (line == 0)
                {
                    spriteCount = 0;
                    interruptedSprites = false;
                    Array.Clear(spriteFetches);
                }
                else if (spriteOverflow && (mask & 0x18) != 0)
                {
                    status |= 0x20;
                }
            }
            Pixels[line * 256 + dot - 1] = RenderPixel(dot - 1);
        }
        if (mapper is Mmc3 or Mmc1 && dot == 256)
        {
            spriteTables = SpritePatternTables();
        }
        if ((mask & 0x18) == 0)
        {
            return;
        }
        if (dot == 257 && line < 240)
        {
            mapper?.LineRendered(line);
        }
        if (mapper is not null && (dot & 3) == 0)
        {
            mapper.DriveA12(FetchUpperTable());
        }
        if (!addressLoaded && (dot & 7) == 7 && dot is <= 255 or 327 or 335)
        {
            fetchedColumns++;
        }
        if (dot == 255)
        {
            pendingRow ??= AdvanceRow(address);
        }
        if (dot == 256)
        {
            address = pendingRow ?? address;
            fetchedColumns = 0;
        }
        if (dot == 258)
        {
            address = (address & 0x7BE0) | (temporary & 0x041F);
        }
        if (dot is >= 257 and <= 320)
        {
            spriteAddress = 0;
        }
        if (line == preRenderLine && dot is >= 280 and <= 304)
        {
            address = (address & 0x041F) | (temporary & 0x7BE0);
        }
    }

    private void TrackPrefetch()
    {
        var blank = (mask & 0x18) == 0;
        if (blank && dot is 327 or 335)
        {
            skippedPrefetchColumns++;
        }
        if (dot == 335)
        {
            return;
        }
        ref var tile = ref prefetch[(dot - 319) / 8];
        switch ((dot - 319) % 8)
        {
            case 0:
                tile = new Prefetch { MissingName = blank };
                break;
            case 2:
                tile.MissingAttribute = blank;
                break;
            case 4 when blank:
                tile.MissingPlanes |= 1;
                break;
            case 6 when blank:
                tile.MissingPlanes |= 2;
                break;
        }
    }

    private bool FetchUpperTable()
    {
        if ((dot & 4) == 0 || dot >= 336)
        {
            return false;
        }
        if (dot is >= 260 and < 324)
        {
            return (spriteTables & (1 << ((dot - 260) / 8))) != 0;
        }
        return (control & 0x10) != 0;
    }

    private int SpritePatternTables()
    {
        if (line == 239)
        {
            lastVisibleSpriteTables = SelectedSpriteTables(SpriteHeight);
        }
        if ((control & 0x20) == 0)
        {
            return (control & 8) switch
            {
                0 => 0,
                _ => 255
            };
        }
        if (line == 239 || line == preRenderLine)
        {
            return lastVisibleSpriteTables;
        }
        return SelectedSpriteTables(16);
    }

    private int SelectedSpriteTables(int height)
    {
        var upper = 0xFF;
        var slot = 0;
        for (var offset = 0; offset < sprites.Length && slot < 8; offset += 4)
        {
            var row = line - sprites[offset];
            if (row >= 0 && row < height)
            {
                if ((sprites[offset + 1] & 1) == 0)
                {
                    upper &= ~(1 << slot);
                }
                slot++;
            }
        }
        return upper;
    }

    private int AdvanceRow(int current)
    {
        if ((current & 0x7000) != 0x7000)
        {
            return current + 0x1000;
        }
        var row = (current >> 5) & 31;
        if (row == 29)
        {
            row = 0;
            current ^= 0x800;
        }
        else
        {
            row = (row + 1) & 31;
        }
        return (current & 0x0C1F) | (row << 5);
    }

    private PatternFetch SpritePattern(int offset, byte flags, int row)
    {
        if ((flags & 0x80) != 0)
        {
            row ^= 7 + ((control >> 2) & 8);
        }
        var tile = sprites[offset + 1];
        var pattern = ((control & 8) << 9) | (tile << 4);
        if ((control & 0x20) != 0)
        {
            pattern = ((tile & 1) << 12) | ((tile & 0xFE) << 4) | ((row & 8) << 1);
        }
        return MapPattern(pattern + (row & 7));
    }

    private void FetchSprite()
    {
        var enabled = (mask & 0x18) != 0;
        if ((dot & 7) == 7)
        {
            fetchingSprite = enabled;
            return;
        }
        if (dot == 259)
        {
            SelectSprites();
            interruptedSprites = false;
        }
        interruptedSprites |= !fetchingSprite || !enabled;
        if (!fetchingSprite)
        {
            return;
        }
        var index = (dot - 259) / 8;
        ref var fetch = ref spriteFetches[index];
        if (index >= spriteCount)
        {
            fetch = default;
            return;
        }
        if ((dot & 7) == 3)
        {
            var offset = spriteRow[index];
            var flags = sprites[offset + 2];
            fetch.Row = line - sprites[offset];
            fetch.Height = SpriteHeight;
            fetch.Flipped = (flags & 64) != 0;
            fetch.Pattern = SpritePattern(offset, flags, fetch.Row);
            fetch.Low = fetch.OriginalLow = 255;
            if (enabled)
            {
                fetch.OriginalLow = patterns[fetch.Pattern.Low];
                fetch.Low = PatternByte(Graphics.Sprites ?? patterns, fetch.Pattern.Low);
            }
            return;
        }
        fetch.High = fetch.OriginalHigh = 255;
        if (enabled)
        {
            var pattern = MapPattern(fetch.Pattern.Address);
            fetch.OriginalHigh = patterns[pattern.High];
            fetch.High = PatternByte(Graphics.Sprites ?? patterns, pattern.High);
            if (mapper is Mmc4 latch)
            {
                latch.PatternRead(pattern.Address + 8);
            }
        }
    }

    private void SelectSprites()
    {
        spriteCount = 0;
        spriteOverflow = false;
        var height = SpriteHeight;
        var offset = evaluationStart;
        for (; offset < sprites.Length && spriteCount < spriteRow.Length; offset += 4)
        {
            var y = line - sprites[offset];
            if (y >= 0 && y < height)
            {
                spriteRow[spriteCount++] = offset;
            }
        }
        for (; offset < sprites.Length; offset += 5)
        {
            var y = line - sprites[offset];
            if (y >= 0 && y < height)
            {
                spriteOverflow = true;
                return;
            }
        }
    }

    private byte RenderPixel(int x)
    {
        var index = 0;
        var backgroundOpaque = false;
        if ((x & 7) == 0)
        {
            spritesVisible = (layerMask & 16) != 0;
        }
        if ((layerMask & 8) != 0 && (x >= 8 || (mask & 2) != 0))
        {
            index = Background(x, out backgroundOpaque);
        }
        if (spritesVisible && (x >= 8 || (mask & 4) != 0))
        {
            index = Sprite(x, index, backgroundOpaque);
        }
        if ((mask & 0x18) == 0)
        {
            var displayAddress = previousDisplayAddress ?? DataAddress;
            if ((displayAddress & 0x3F00) == 0x3F00)
            {
                index = PaletteIndex(displayAddress);
            }
        }
        var color = Graphics.Color(index, palette[index]);
        if ((mask & 1) != 0)
        {
            return (byte)(color & 0x30);
        }
        return color;
    }

    private int BackgroundLocation(int origin, int column)
    {
        var horizontal = (origin & 31) + column;
        var location = (origin & 0x0FE0) | (horizontal & 31);
        if ((horizontal & 32) != 0)
        {
            location ^= 0x400;
        }
        return location;
    }

    private BackgroundFetch BackgroundTile(int column)
    {
        if (splitBackground)
        {
            return splitTiles[column];
        }
        var location = BackgroundLocation(address, Math.Max(0, column - skippedPrefetchColumns));
        return new BackgroundFetch(location, location, address >> 12);
    }

    private void SplitBackground(int nextAddress)
    {
        if (line >= 240 && line < preRenderLine || (mask & 0x18) == 0)
        {
            splitBackground = false;
            return;
        }

        if (dot is >= 319 and <= 334)
        {
            SplitTiles(nextAddress, dot - 311, 1);
        }
        else if (dot is >= 335 and <= 339)
        {
            SplitTiles(nextAddress, 20, 0);
        }
        else if (dot == 340)
        {
            SplitTiles(nextAddress, 24, 1);
        }
        else if (line < 240 && dot <= 256)
        {
            SplitTiles(nextAddress, dot + 25, 1);
            if (dot == 254)
            {
                pendingRow = AdvanceRow(address) & nextAddress;
            }
            else if (dot is 255 or 256)
            {
                pendingRow = nextAddress;
            }
        }
    }

    private void SplitTiles(int nextAddress, int namePhase, int firstColumn)
    {
        var firstName = namePhase >> 3;
        var firstAttribute = (namePhase - 2) >> 3;
        var patternDelay = 4;
        if (line == preRenderLine && dot is >= 319 and <= 334)
        {
            patternDelay = 5;
        }
        var firstRow = (namePhase - patternDelay) >> 3;
        for (var column = 0; column < splitTiles.Length; column++)
        {
            var fetch = BackgroundTile(column);
            if (column >= firstRow)
            {
                fetch = fetch with { Row = nextAddress >> 12 };
            }
            if (column >= firstAttribute)
            {
                var location = BackgroundLocation(nextAddress, column - firstName + firstColumn);
                fetch = fetch with { Attribute = location };
                if (column >= firstName)
                {
                    fetch = fetch with { Name = location };
                }
            }
            splitTiles[column] = fetch;
        }
        splitBackground = true;
    }

    private void FetchBackgroundPattern(int column)
    {
        if ((dot & 7) == 5)
        {
            backgroundTables[column] = (control & 16) << 8;
            if (mapper is Mmc3 or Mmc4)
            {
                var pattern = PatternAddress(column, BackgroundTile(column));
                backgroundPatterns[column] = new PatternFetch(pattern, mapper.CharacterOffset(pattern), 0);
            }
        }
        else if (mapper is Mmc3 or Mmc4)
        {
            var pattern = backgroundPatterns[column];
            backgroundPatterns[column] = pattern with { High = mapper.CharacterOffset(pattern.Address + 8) };
            if (mapper is Mmc4 latch && (mask & 0x18) != 0)
            {
                latch.PatternRead(pattern.Address + 8);
            }
        }
    }

    private int PatternAddress(int column, BackgroundFetch fetch)
    {
        var tile = ReadName(fetch.Name);
        if (column < prefetch.Length && prefetch[column].MissingName)
        {
            tile = 0xFF;
        }
        return backgroundTables[column] + tile * 16 + fetch.Row;
    }

    private PatternFetch MapPattern(int pattern)
    {
        var offset = mapper?.CharacterOffset(pattern) ?? pattern;
        return new PatternFetch(pattern, offset, offset + 8);
    }

    private PatternFetch MapBackground(Mmc5 banks, int column, BackgroundFetch fetch)
    {
        var pattern = PatternAddress(column, fetch);
        var offset = banks.BackgroundOffset(pattern, fetch.Name);
        return new PatternFetch(pattern, offset, offset + 8);
    }

    private int Background(int x, out bool opaque)
    {
        var horizontal = fineX + x;
        var column = horizontal >> 3;
        var fetch = BackgroundTile(column);
        var pattern = mapper switch
        {
            Mmc3 or Mmc4 => backgroundPatterns[column],
            Mmc5 banks => MapBackground(banks, column, fetch),
            _ => MapPattern(PatternAddress(column, fetch))
        };
        var bit = 7 - (horizontal & 7);
        var missed = column switch
        {
            0 or 1 => prefetch[column],
            _ => default
        };
        var color = Texel(Graphics.Backgrounds ?? patterns, pattern, bit) | missed.MissingPlanes;
        opaque = color != 0;
        if (Graphics.Backgrounds is not null)
        {
            opaque = (Texel(patterns, pattern, bit) | missed.MissingPlanes) != 0;
        }
        if (color == 0)
        {
            return 0;
        }
        var location = fetch.Attribute;
        var attribute = (location & 0xC00) | 0x3C0 | ((location >> 4) & 0x38) | ((location >> 2) & 7);
        var shift = ((location >> 4) & 4) | (location & 2);
        var group = (mapper as Mmc5)?.BackgroundPalette(fetch.Name) ?? ((ReadName(attribute) >> shift) & 3);
        if (missed.MissingAttribute)
        {
            group = 3;
        }
        if (Sampled is not null)
        {
            Capture(pattern, group, x, -1, 0, x - (horizontal & 7), line - (pattern.Address & 7), 1);
        }
        return group * 4 + color;
    }

    private int Sprite(int x, int background, bool backgroundOpaque)
    {
        for (var index = 0; index < spriteCount; index++)
        {
            var offset = spriteRow[index];
            var column = x - sprites[offset + 3];
            if (column is < 0 or > 7)
            {
                continue;
            }
            var flags = sprites[offset + 2];
            var row = line - sprites[offset] - 1;
            var height = SpriteHeight;
            var checkHit = offset == 0 && x < 255 && backgroundOpaque && (layerMask & 16) != 0;
            PatternFetch location;
            int color;
            if (interruptedSprites)
            {
                ref var fetch = ref spriteFetches[index];
                if (checkHit && fetch.Color(column, true) != 0)
                {
                    status |= 0x40;
                }
                color = fetch.Color(column, false);
                location = fetch.Pattern;
                row = fetch.Row;
                height = fetch.Height;
            }
            else
            {
                if ((flags & 0x40) == 0)
                {
                    column ^= 7;
                }
                location = SpritePattern(offset, flags, row);
                if (checkHit && Texel(patterns, location, column) != 0)
                {
                    status |= 0x40;
                }
                color = Texel(Graphics.Sprites ?? patterns, location, column);
            }
            if (color == 0)
            {
                continue;
            }
            if (Sampled is not null)
            {
                Capture(location, 4 + (flags & 3), x, offset / 4, flags, sprites[offset + 3],
                    line - (row & 7), height / 8);
            }
            if (background != 0 && (flags & 0x20) != 0)
            {
                return background;
            }
            return 0x10 + (flags & 3) * 4 + color;
        }
        if (interruptedSprites && x == 255 && background == 0)
        {
            for (var index = spriteCount; index < spriteFetches.Length; index++)
            {
                var color = spriteFetches[index].Color(0, false);
                if (color != 0)
                {
                    return 0x1C + color;
                }
            }
        }
        return background;
    }

    private void Capture(PatternFetch pattern, int group, int x, int sprite, byte flags, int left, int top, int rows)
    {
        var tile = pattern.Address & ~15;
        var offset = pattern.Low & ~15;
        var slot = group * 4;
        Sampled?.Invoke(new TileSample(offset, tile, group, palette[slot + 1], palette[slot + 2],
            palette[slot + 3], x, line, sprite, flags, left, top, rows));
    }

    private byte PatternByte(byte[] layer, int offset) => offset switch
    {
        _ when mapper is CnromProtect { Enabled: false } => 1,
        _ when offset < layer.Length => layer[offset],
        _ => patterns[offset]
    };

    private int Texel(byte[] layer, PatternFetch pattern, int shift)
    {
        return ((PatternByte(layer, pattern.Low) >> shift) & 1) | (((PatternByte(layer, pattern.High) >> shift) & 1) << 1);
    }
}
