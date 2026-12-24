namespace Ps1Recompiler.Runtime.Hardware;

public sealed class Gpu(Interrupts interrupts, VideoTiming timing, Scheduler scheduler)
{
    private readonly uint[] packet = new uint[16];
    private readonly Rasterizer rasterizer = new();
    private int received;
    private int expected;
    private bool polyline;
    private bool shadedLine;
    private int lineWords;
    private LineVertex previous;
    private uint lineCommand;
    private int uploadWords;
    private int downloadWords;
    private Transfer transfer;
    private uint drawingAreaStart;
    private uint drawingAreaEnd;
    private uint drawingOffset;
    private uint textureWindow;
    private uint drawingMode;
    private uint latch;
    private uint direction;
    private uint displayMode;
    private bool displayDisabled = true;
    private bool interruptRequested;
    private int displayX;
    private int displayY;
    private int horizontalStart = 0x260;
    private int horizontalEnd = 0xC60;
    private int verticalStart = 16;
    private int verticalEnd = 256;
    private bool oddField;

    private struct Transfer
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Column;
        public int Row;
    }

    private readonly record struct LineVertex(int X, int Y, uint Color);

    public ushort[] Memory => rasterizer.Memory;

    public long Primitives { get; private set; }

    public int DotDivider => (displayMode & 0x43) switch
    {
        0 => 10,
        1 => 8,
        2 => 5,
        3 => 4,
        _ => 7
    };

    public bool IsInterlaced => (displayMode & 0x20) != 0;

    private bool IsDoubleHeight => (displayMode & 0x24) == 0x24;

    public void EndFrame()
    {
        oddField = !oddField;
    }

    public uint ReadStatus()
    {
        var status = drawingMode & 0x7FF | 0x1C000000 | direction << 29;
        status |= rasterizer.MaskBits << 11;
        status |= (drawingMode >> 11 & 1) << 15;
        status |= (displayMode >> 6 & 1) << 16;
        status |= (displayMode & 0x3F) << 17;
        if (displayDisabled)
        {
            status |= 1 << 23;
        }

        if (interruptRequested)
        {
            status |= 1 << 24;
        }

        if (direction != 0)
        {
            status |= 1 << 25;
        }

        var line = timing.CurrentLine(scheduler.Now);
        if (!IsInterlaced || oddField)
        {
            status |= 1 << 13;
        }

        var odd = (line & 1) != 0;
        if (IsDoubleHeight)
        {
            odd = oddField;
        }

        if (odd && line < timing.VisibleLines)
        {
            status |= 0x80000000;
        }

        return status;
    }

    public uint ReadData()
    {
        if (downloadWords == 0)
        {
            return latch;
        }

        downloadWords--;
        latch = Download() | Download() << 16;
        return latch;
    }

    public void WriteDisplay(uint value)
    {
        switch (value >> 24 & 0x3F)
        {
            case 0:
                Reset();
                break;
            case 1:
                ClearPacket();
                break;
            case 2:
                interruptRequested = false;
                break;
            case 3:
                displayDisabled = (value & 1) != 0;
                break;
            case 4:
                direction = value & 3;
                break;
            case 5:
                displayX = (int)value & 0x3FE;
                displayY = (int)(value >> 10) & 0x1FF;
                break;
            case 6:
                horizontalStart = (int)value & 0xFFF;
                horizontalEnd = (int)(value >> 12) & 0xFFF;
                break;
            case 7:
                verticalStart = (int)value & 0x3FF;
                verticalEnd = (int)(value >> 10) & 0x3FF;
                break;
            case 8:
                displayMode = value & 0xFF;
                timing.IsPal = (value & 8) != 0;
                break;
            case >= 16 and < 32:
                latch = (value & 15) switch
                {
                    2 => textureWindow,
                    3 => drawingAreaStart,
                    4 => drawingAreaEnd,
                    5 => drawingOffset,
                    7 => 2,
                    8 => 0,
                    _ => latch
                };
                break;
        }
    }

    public void WriteCommand(uint value)
    {
        if (uploadWords > 0)
        {
            uploadWords--;
            Upload((ushort)value);
            Upload((ushort)(value >> 16));
            return;
        }

        if (polyline)
        {
            ContinueLine(value);
            return;
        }

        if (received == 0)
        {
            expected = PacketLength(value);
        }

        packet[received++] = value;
        if (received < expected)
        {
            return;
        }

        received = 0;
        Execute();
    }

    public VideoFrame Capture()
    {
        var width = Math.Clamp((horizontalEnd - horizontalStart) / DotDivider + 2 & ~3, 0, 720);
        var height = Math.Clamp(verticalEnd - verticalStart, 0, timing.VisibleLines);
        if (IsDoubleHeight)
        {
            height *= 2;
        }

        if (width == 0 || height == 0)
        {
            return new VideoFrame(320, 240, new byte[320 * 240 * 3]);
        }

        var pixels = new byte[width * height * 3];
        if (displayDisabled)
        {
            return new VideoFrame(width, height, pixels);
        }

        var target = 0;
        for (var row = 0; row < height; row++)
        {
            var line = (displayY + row & 511) * 1024;
            for (var column = 0; column < width; column++)
            {
                if ((displayMode & 0x10) != 0)
                {
                    var offset = displayX * 2 + column * 3;
                    for (var channel = 0; channel < 3; channel++)
                    {
                        var position = offset + channel;
                        pixels[target++] = (byte)(Memory[line + (position >> 1 & 1023)] >> (position & 1) * 8);
                    }

                    continue;
                }

                var color = Memory[line + (displayX + column & 1023)];
                pixels[target++] = Expand(color);
                pixels[target++] = Expand(color >> 5);
                pixels[target++] = Expand(color >> 10);
            }
        }

        return new VideoFrame(width, height, pixels);
    }

    private byte Expand(int channel)
    {
        channel &= 31;
        return (byte)(channel << 3 | channel >> 2);
    }

    private void Reset()
    {
        ClearPacket();
        interruptRequested = false;
        displayDisabled = true;
        direction = 0;
        displayX = 0;
        displayY = 0;
        horizontalStart = 0x200;
        horizontalEnd = 0xC00;
        verticalStart = 16;
        verticalEnd = 256;
        displayMode = 0;
        foreach (var setting in new[] { 0xE1000000, 0xE2000000, 0xE3000000, 0xE4000000, 0xE5000000, 0xE6000000 })
        {
            Configure(setting);
        }
    }

    private void ClearPacket()
    {
        received = 0;
        polyline = false;
        uploadWords = 0;
        downloadWords = 0;
    }

    private int PacketLength(uint command)
    {
        var operation = command >> 24;
        switch (operation >> 5)
        {
            case 0:
                if (operation == 2)
                {
                    return 3;
                }

                return 1;
            case 1:
                var vertices = 3 + (int)(operation >> 3 & 1);
                var perVertex = 1 + (int)(operation >> 2 & 1);
                var length = 1 + vertices * perVertex;
                if ((operation & 16) != 0)
                {
                    length += vertices - 1;
                }

                return length;
            case 2:
                return 3 + (int)(operation >> 4 & 1);
            case 3:
                var words = 2 + (int)(operation >> 2 & 1);
                if ((operation & 0x18) == 0)
                {
                    words++;
                }

                return words;
            case 4:
                return 4;
            case 5 or 6:
                return 3;
            default:
                return 1;
        }
    }

    private void Execute()
    {
        var command = packet[0];
        switch (command >> 29)
        {
            case 0:
                if (command >> 24 == 2)
                {
                    rasterizer.Fill((int)packet[1] & 0x3F0, (int)(packet[1] >> 16) & 0x1FF,
                        ((int)packet[2] & 0x3FF) + 15 & ~15, (int)(packet[2] >> 16) & 0x1FF, command);
                }
                else if (command >> 24 == 0x1F)
                {
                    interruptRequested = true;
                    interrupts.Request(InterruptSource.Graphics);
                }

                break;
            case 1:
                Primitives++;
                DrawPolygon();
                break;
            case 2:
                Primitives++;
                DrawLine();
                break;
            case 3:
                Primitives++;
                DrawRectangle();
                break;
            case 4:
                rasterizer.Copy((int)packet[1] & 1023, (int)(packet[1] >> 16) & 511, (int)packet[2] & 1023, (int)(packet[2] >> 16) & 511,
                    Extent(packet[3], 1023), Extent(packet[3] >> 16, 511));
                break;
            case 5:
                BeginTransfer();
                uploadWords = transfer.Width * transfer.Height + 1 >> 1;
                break;
            case 6:
                BeginTransfer();
                downloadWords = transfer.Width * transfer.Height + 1 >> 1;
                break;
            default:
                Configure(command);
                break;
        }
    }

    private int Extent(uint value, int mask)
    {
        return ((int)(value & 0xFFFF) - 1 & mask) + 1;
    }

    private void BeginTransfer()
    {
        transfer = new Transfer
        {
            X = (int)packet[1] & 1023,
            Y = (int)(packet[1] >> 16) & 511,
            Width = Extent(packet[2], 1023),
            Height = Extent(packet[2] >> 16, 511)
        };
    }

    private int NextTransferAddress()
    {
        var address = (transfer.Y + transfer.Row & 511) * 1024 + (transfer.X + transfer.Column & 1023);
        transfer.Column++;
        if (transfer.Column == transfer.Width)
        {
            transfer.Column = 0;
            transfer.Row++;
        }

        return address;
    }

    private void Upload(ushort value)
    {
        if (transfer.Row < transfer.Height)
        {
            rasterizer.Store(NextTransferAddress(), value);
        }
    }

    private uint Download()
    {
        if (transfer.Row >= transfer.Height)
        {
            return 0;
        }

        return Memory[NextTransferAddress()];
    }

    private void Configure(uint command)
    {
        switch (command >> 24)
        {
            case 0xE1:
                drawingMode = command & 0x3FFF;
                rasterizer.SetMode(drawingMode);
                break;
            case 0xE2:
                textureWindow = command & 0xFFFFF;
                rasterizer.SetWindow(textureWindow);
                break;
            case 0xE3:
                drawingAreaStart = command & 0x7FFFF;
                rasterizer.Left = (int)command & 1023;
                rasterizer.Top = (int)(command >> 10) & 511;
                break;
            case 0xE4:
                drawingAreaEnd = command & 0x7FFFF;
                rasterizer.Right = (int)command & 1023;
                rasterizer.Bottom = (int)(command >> 10) & 511;
                break;
            case 0xE5:
                drawingOffset = command & 0x3FFFFF;
                rasterizer.OffsetX = (int)(command << 21) >> 21;
                rasterizer.OffsetY = (int)(command << 10) >> 21;
                break;
            case 0xE6:
                rasterizer.MaskBits = command & 3;
                break;
        }
    }

    private Vertex Position(uint word, uint color)
    {
        return new Vertex
        {
            X = ((int)(word << 21) >> 21) + rasterizer.OffsetX,
            Y = ((int)(word << 5) >> 21) + rasterizer.OffsetY,
            Red = (int)color & 255,
            Green = (int)(color >> 8) & 255,
            Blue = (int)(color >> 16) & 255
        };
    }

    private void DrawPolygon()
    {
        var command = packet[0] >> 24;
        var shaded = (command & 16) != 0;
        var textured = (command & 4) != 0;
        var count = 3 + (int)(command >> 3 & 1);
        Span<Vertex> vertices = stackalloc Vertex[4];
        var index = 1;
        var palette = 0u;
        for (var vertex = 0; vertex < count; vertex++)
        {
            var color = packet[0];
            if (shaded && vertex > 0)
            {
                color = packet[index++];
            }

            vertices[vertex] = Position(packet[index++], color);
            if (!textured)
            {
                continue;
            }

            var coordinates = packet[index++];
            vertices[vertex].U = (int)coordinates & 255;
            vertices[vertex].V = (int)(coordinates >> 8) & 255;
            if (vertex == 0)
            {
                palette = coordinates >> 16;
            }
            else if (vertex == 1)
            {
                drawingMode = drawingMode & ~0x9FFu | coordinates >> 16 & 0x9FF;
                rasterizer.SetMode(drawingMode);
            }
        }

        var style = new DrawStyle(textured, (command & 2) != 0, textured && (command & 1) != 0, shaded, palette);
        rasterizer.Triangle(vertices[0], vertices[1], vertices[2], style);
        if (count == 4)
        {
            rasterizer.Triangle(vertices[1], vertices[3], vertices[2], style);
        }
    }

    private void DrawRectangle()
    {
        var command = packet[0] >> 24;
        var textured = (command & 4) != 0;
        var start = Position(packet[1], packet[0]);
        var index = 2;
        var palette = 0u;
        if (textured)
        {
            start.U = (int)packet[index] & 255;
            start.V = (int)(packet[index] >> 8) & 255;
            palette = packet[index++] >> 16;
        }

        var (width, height) = (command >> 3 & 3) switch
        {
            0 => ((int)packet[index] & 1023, (int)(packet[index] >> 16) & 511),
            1 => (1, 1),
            2 => (8, 8),
            _ => (16, 16)
        };
        rasterizer.Rectangle(start, width, height, new DrawStyle(textured, (command & 2) != 0, textured && (command & 1) != 0, false, palette));
    }

    private void DrawLine()
    {
        lineCommand = packet[0] >> 24;
        shadedLine = (lineCommand & 16) != 0;
        var first = Position(packet[1], packet[0]);
        var color = packet[0];
        var end = packet[2];
        if (shadedLine)
        {
            color = packet[2];
            end = packet[3];
        }

        var second = Position(end, color);
        rasterizer.Line(first, second, LineStyle());
        polyline = (lineCommand & 8) != 0;
        lineWords = 0;
        previous = new LineVertex(second.X, second.Y, color);
    }

    private DrawStyle LineStyle()
    {
        return new DrawStyle(false, (lineCommand & 2) != 0, false, shadedLine, 0);
    }

    private void ContinueLine(uint value)
    {
        if (lineWords == 0 && (value & 0xF000F000) == 0x50005000)
        {
            polyline = false;
            return;
        }

        if (shadedLine && lineWords == 0)
        {
            packet[0] = value;
            lineWords = 1;
            return;
        }

        var color = previous.Color;
        if (shadedLine)
        {
            color = packet[0];
        }

        var first = Position(0, previous.Color);
        first.X = previous.X;
        first.Y = previous.Y;
        var second = Position(value, color);
        rasterizer.Line(first, second, LineStyle());
        previous = new LineVertex(second.X, second.Y, color);
        lineWords = 0;
    }
}
