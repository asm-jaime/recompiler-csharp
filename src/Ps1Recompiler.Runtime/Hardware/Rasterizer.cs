namespace Ps1Recompiler.Runtime.Hardware;

public struct Vertex
{
    public int X;
    public int Y;
    public int Red;
    public int Green;
    public int Blue;
    public int U;
    public int V;
}

public readonly record struct DrawStyle(bool Textured, bool Transparent, bool Raw, bool Shaded, uint Palette);

public sealed class Rasterizer
{
    private const int Width = 1024;
    private const int Height = 512;
    private const int FractionBits = 16;
    private const long Half = 1 << FractionBits - 1;
    private readonly int[] ditherOffsets = [-4, 0, -3, 1, 2, -2, 3, -1, -3, 1, -4, 0, 3, -1, 2, -2];
    private int pageX;
    private int pageY;
    private int depth;
    private int blending;
    private bool dithering;
    private bool flipX;
    private bool flipY;
    private int windowMaskU = -1;
    private int windowMaskV = -1;
    private int windowOffsetU;
    private int windowOffsetV;
    private int paletteAddress;

    public ushort[] Memory { get; } = new ushort[Width * Height];

    public int Left { get; set; }

    public int Top { get; set; }

    public int Right { get; set; }

    public int Bottom { get; set; }

    public int OffsetX { get; set; }

    public int OffsetY { get; set; }

    public uint MaskBits { get; set; }

    public void SetMode(uint mode)
    {
        pageX = (int)(mode & 15) * 64;
        pageY = (int)(mode >> 4 & 1) * 256;
        blending = (int)(mode >> 5 & 3);
        depth = (int)(mode >> 7 & 3);
        dithering = (mode & 0x200) != 0;
        flipX = (mode & 0x1000) != 0;
        flipY = (mode & 0x2000) != 0;
    }

    public void SetWindow(uint window)
    {
        windowMaskU = ~((int)(window & 31) * 8);
        windowMaskV = ~((int)(window >> 5 & 31) * 8);
        windowOffsetU = (int)(window >> 10 & window & 31) * 8;
        windowOffsetV = (int)(window >> 15 & window >> 5 & 31) * 8;
    }

    public void Store(int address, ushort value)
    {
        if ((MaskBits & 2) != 0 && (Memory[address] & 0x8000) != 0)
        {
            return;
        }

        Memory[address] = (ushort)(value | (MaskBits & 1) << 15);
    }

    public void Fill(int left, int top, int width, int height, uint color)
    {
        var value = (ushort)(color >> 3 & 31 | (color >> 11 & 31) << 5 | (color >> 19 & 31) << 10);
        for (var row = 0; row < height; row++)
        {
            var line = (top + row & Height - 1) * Width;
            for (var column = 0; column < width; column++)
            {
                Memory[line + (left + column & Width - 1)] = value;
            }
        }
    }

    public void Copy(int fromX, int fromY, int toX, int toY, int width, int height)
    {
        Span<ushort> line = stackalloc ushort[Width];
        for (var row = 0; row < height; row++)
        {
            var source = (fromY + row & Height - 1) * Width;
            var target = (toY + row & Height - 1) * Width;
            for (var column = 0; column < width; column++)
            {
                line[column] = Memory[source + (fromX + column & Width - 1)];
            }

            for (var column = 0; column < width; column++)
            {
                Store(target + (toX + column & Width - 1), line[column]);
            }
        }
    }

    public void Rectangle(Vertex start, int width, int height, DrawStyle style)
    {
        SetPalette(style);
        var stepU = 1;
        var stepV = 1;
        if (flipX)
        {
            stepU = -1;
        }

        if (flipY)
        {
            stepV = -1;
        }

        for (var row = Math.Max(0, Top - start.Y); row < height && start.Y + row <= Bottom; row++)
        {
            var line = (start.Y + row) * Width;
            var v = start.V + row * stepV & 255;
            for (var column = Math.Max(0, Left - start.X); column < width && start.X + column <= Right; column++)
            {
                Plot(line + start.X + column, start.Red, start.Green, start.Blue, start.U + column * stepU & 255, v, 0, style);
            }
        }
    }

    public void Line(Vertex first, Vertex second, DrawStyle style)
    {
        var deltaX = second.X - first.X;
        var deltaY = second.Y - first.Y;
        var steps = Math.Max(Math.Abs(deltaX), Math.Abs(deltaY));
        if (Math.Abs(deltaX) >= Width || Math.Abs(deltaY) >= Height)
        {
            return;
        }

        var divisor = Math.Max(1, steps);
        for (var step = 0; step <= steps; step++)
        {
            var x = first.X + (int)Math.Floor((double)deltaX * step / divisor + 0.5);
            var y = first.Y + (int)Math.Floor((double)deltaY * step / divisor + 0.5);
            if (x < Left || x > Right || y < Top || y > Bottom)
            {
                continue;
            }

            var red = first.Red + (second.Red - first.Red) * step / divisor;
            var green = first.Green + (second.Green - first.Green) * step / divisor;
            var blue = first.Blue + (second.Blue - first.Blue) * step / divisor;
            Plot(y * Width + x, red, green, blue, 0, 0, Dither(x, y, dithering), style);
        }
    }

    public void Triangle(Vertex a, Vertex b, Vertex c, DrawStyle style)
    {
        var area = (long)(b.X - a.X) * (c.Y - a.Y) - (long)(c.X - a.X) * (b.Y - a.Y);
        if (area == 0)
        {
            return;
        }

        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }

        var left = Math.Min(a.X, Math.Min(b.X, c.X));
        var right = Math.Max(a.X, Math.Max(b.X, c.X));
        var top = Math.Min(a.Y, Math.Min(b.Y, c.Y));
        var bottom = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        if (right - left >= Width || bottom - top >= Height)
        {
            return;
        }

        left = Math.Max(left, Left);
        right = Math.Min(right, Right);
        top = Math.Max(top, Top);
        bottom = Math.Min(bottom, Bottom);
        SetPalette(style);
        var red = new Gradient(a, b, c, area, a.Red, b.Red, c.Red);
        var green = new Gradient(a, b, c, area, a.Green, b.Green, c.Green);
        var blue = new Gradient(a, b, c, area, a.Blue, b.Blue, c.Blue);
        var u = new Gradient(a, b, c, area, a.U, b.U, c.U);
        var v = new Gradient(a, b, c, area, a.V, b.V, c.V);
        var first = new Edge(b, c);
        var second = new Edge(c, a);
        var third = new Edge(a, b);
        var dithered = dithering && (style.Shaded || style.Textured && !style.Raw);
        for (var y = top; y <= bottom; y++)
        {
            var start = left;
            var end = right;
            first.Clip(y, ref start, ref end);
            second.Clip(y, ref start, ref end);
            third.Clip(y, ref start, ref end);
            if (start > end)
            {
                continue;
            }

            var redValue = red.At(start, y);
            var greenValue = green.At(start, y);
            var blueValue = blue.At(start, y);
            var uValue = u.At(start, y);
            var vValue = v.At(start, y);
            var address = y * Width + start;
            for (var x = start; x <= end; x++)
            {
                Plot(address++, (int)(redValue >> FractionBits), (int)(greenValue >> FractionBits), (int)(blueValue >> FractionBits),
                    (int)(uValue >> FractionBits) & 255, (int)(vValue >> FractionBits) & 255, Dither(x, y, dithered), style);
                redValue += red.StepX;
                greenValue += green.StepX;
                blueValue += blue.StepX;
                uValue += u.StepX;
                vValue += v.StepX;
            }
        }
    }

    private readonly struct Gradient
    {
        public readonly long StepX;
        private readonly long stepY;
        private readonly long origin;
        private readonly int originX;
        private readonly int originY;

        public Gradient(Vertex a, Vertex b, Vertex c, long area, int first, int second, int third)
        {
            var alongFirst = second - first;
            var alongSecond = third - first;
            StepX = ((long)alongFirst * (c.Y - a.Y) - (long)alongSecond * (b.Y - a.Y) << FractionBits) / area;
            stepY = ((long)alongSecond * (b.X - a.X) - (long)alongFirst * (c.X - a.X) << FractionBits) / area;
            origin = ((long)first << FractionBits) + Half;
            originX = a.X;
            originY = a.Y;
        }

        public long At(int x, int y)
        {
            return origin + (x - originX) * StepX + (y - originY) * stepY;
        }
    }

    private readonly struct Edge
    {
        private readonly long stepX;
        private readonly long stepY;
        private readonly long constant;

        public Edge(Vertex from, Vertex to)
        {
            stepX = from.Y - to.Y;
            stepY = to.X - from.X;
            constant = -(stepX * from.X + stepY * from.Y);
            if (!(stepX > 0 || stepX == 0 && stepY > 0))
            {
                constant--;
            }
        }

        public void Clip(int y, ref int start, ref int end)
        {
            var value = constant + stepY * y;
            if (stepX > 0)
            {
                start = (int)Math.Max(start, -FloorDivide(value, stepX));
            }
            else if (stepX < 0)
            {
                end = (int)Math.Min(end, FloorDivide(value, -stepX));
            }
            else if (value < 0)
            {
                end = start - 1;
            }
        }

        private long FloorDivide(long value, long divisor)
        {
            var quotient = value / divisor;
            if (value % divisor < 0)
            {
                quotient--;
            }

            return quotient;
        }
    }

    private int Dither(int x, int y, bool active)
    {
        if (!active)
        {
            return 0;
        }

        return ditherOffsets[(y & 3) * 4 + (x & 3)];
    }

    private void SetPalette(DrawStyle style)
    {
        paletteAddress = (int)(style.Palette >> 6 & 511) * Width + (int)(style.Palette & 63) * 16;
    }

    private int Texel(int u, int v)
    {
        u = u & windowMaskU | windowOffsetU;
        v = v & windowMaskV | windowOffsetV;
        var line = (pageY + v) * Width;
        switch (depth)
        {
            case 0:
                var four = Memory[line + (pageX + (u >> 2) & Width - 1)] >> (u & 3) * 4 & 15;
                return Memory[paletteAddress + four & Memory.Length - 1];
            case 1:
                var eight = Memory[line + (pageX + (u >> 1) & Width - 1)] >> (u & 1) * 8 & 255;
                return Memory[paletteAddress + eight & Memory.Length - 1];
            default:
                return Memory[line + (pageX + u & Width - 1)];
        }
    }

    private int Channel(int value, int dither)
    {
        return Math.Clamp(value + dither, 0, 255) >> 3;
    }

    private void Plot(int address, int red, int green, int blue, int u, int v, int dither, DrawStyle style)
    {
        var background = (int)Memory[address];
        if ((MaskBits & 2) != 0 && (background & 0x8000) != 0)
        {
            return;
        }

        var mask = (int)(MaskBits & 1) << 15;
        var transparent = style.Transparent;
        if (style.Textured)
        {
            var texel = Texel(u, v);
            if (texel == 0)
            {
                return;
            }

            mask |= texel & 0x8000;
            transparent &= (texel & 0x8000) != 0;
            if (style.Raw)
            {
                red = texel & 31;
                green = texel >> 5 & 31;
                blue = texel >> 10 & 31;
            }
            else
            {
                red = Channel((texel & 31) * red >> 4, dither);
                green = Channel((texel >> 5 & 31) * green >> 4, dither);
                blue = Channel((texel >> 10 & 31) * blue >> 4, dither);
            }
        }
        else
        {
            red = Channel(red, dither);
            green = Channel(green, dither);
            blue = Channel(blue, dither);
        }

        if (transparent)
        {
            red = Blend(background & 31, red);
            green = Blend(background >> 5 & 31, green);
            blue = Blend(background >> 10 & 31, blue);
        }

        Memory[address] = (ushort)(red | green << 5 | blue << 10 | mask);
    }

    private int Blend(int background, int foreground)
    {
        return blending switch
        {
            0 => background + foreground >> 1,
            1 => Math.Min(31, background + foreground),
            2 => Math.Max(0, background - foreground),
            _ => Math.Min(31, background + (foreground >> 2))
        };
    }
}
