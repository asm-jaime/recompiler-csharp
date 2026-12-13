namespace NesRecompiler.Runtime;

internal sealed partial class PictureUnit
{
    private readonly int[] spriteRow = new int[8];
    private int spriteCount;

    private void RenderDot()
    {
        if (line < 240 && dot is >= 1 and <= 256)
        {
            if (dot == 1)
            {
                SelectSprites();
            }
            Pixels[line * 256 + dot - 1] = RenderPixel(dot - 1);
        }
        if ((mask & 0x18) == 0)
        {
            return;
        }
        if (mapper != null && ((dot == 261 && (control & 0x18) == 8) || (dot == 325 && (control & 0x18) == 16)))
        {
            mapper.ClockCounter();
        }
        if (dot == 256)
        {
            AdvanceRow();
        }
        if (dot == 258)
        {
            address = (address & 0x7BE0) | (temporary & 0x041F);
            spriteAddress = 0;
        }
        if (line == 311 && dot is >= 280 and <= 304)
        {
            address = (address & 0x041F) | (temporary & 0x7BE0);
        }
    }

    private void AdvanceRow()
    {
        if ((address & 0x7000) != 0x7000)
        {
            address += 0x1000;
            return;
        }
        address &= 0x0FFF;
        var row = (address >> 5) & 31;
        if (row == 29)
        {
            row = 0;
            address ^= 0x800;
        }
        else
        {
            row = (row + 1) & 31;
        }
        address = (address & 0x0C1F) | (row << 5);
    }

    private void SelectSprites()
    {
        spriteCount = 0;
        if ((mask & 0x18) == 0)
        {
            return;
        }
        var height = 8 + ((control >> 2) & 8);
        for (var offset = 0; offset < sprites.Length; offset += 4)
        {
            var y = line - sprites[offset] - 1;
            if (y < 0 || y >= height)
            {
                continue;
            }
            if (spriteCount == 8)
            {
                status |= 0x20;
                return;
            }
            spriteRow[spriteCount++] = offset;
        }
    }

    private byte RenderPixel(int x)
    {
        var index = 0;
        if ((mask & 8) != 0 && (x >= 8 || (mask & 2) != 0))
        {
            index = Background(x);
        }
        if ((mask & 16) != 0 && (x >= 8 || (mask & 4) != 0))
        {
            index = Sprite(x, index);
        }
        if ((mask & 0x18) == 0 && (address & 0x3F00) == 0x3F00)
        {
            index = PaletteIndex(address);
        }
        if ((mask & 1) != 0)
        {
            return (byte)(palette[index] & 0x30);
        }
        return palette[index];
    }

    private int Background(int x)
    {
        var horizontal = ((address & 31) << 3) + fineX + x;
        var location = (address & 0x0FE0) | ((horizontal >> 3) & 31);
        if (horizontal >= 256)
        {
            location ^= 0x400;
        }
        var tile = names[NameIndex(location)];
        var pattern = ((control & 16) << 8) + tile * 16 + (address >> 12);
        var color = Texel(pattern, 7 - (horizontal & 7));
        if (color == 0)
        {
            return 0;
        }
        var attribute = (location & 0xC00) | 0x3C0 | ((location >> 4) & 0x38) | ((location >> 2) & 7);
        var shift = ((location >> 4) & 4) | (location & 2);
        return ((names[NameIndex(attribute)] >> shift) & 3) * 4 + color;
    }

    private int Sprite(int x, int background)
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
            if ((flags & 0x40) == 0)
            {
                column ^= 7;
            }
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
            var color = Texel(pattern + (row & 7), column);
            if (color == 0)
            {
                continue;
            }
            if (background != 0)
            {
                if (offset == 0 && x < 255)
                {
                    status |= 0x40;
                }
                if ((flags & 0x20) != 0)
                {
                    return background;
                }
            }
            return 0x10 + (flags & 3) * 4 + color;
        }
        return background;
    }

    private int Texel(int pattern, int shift)
    {
        pattern = mapper?.CharacterOffset(pattern) ?? pattern;
        return ((patterns[pattern] >> shift) & 1) | (((patterns[pattern + 8] >> shift) & 1) << 1);
    }
}
