using System.Buffers.Binary;

namespace GenesisRecompiler.Host;

public sealed record GraphicSource(int Offset, int? Pointer = null, int PackedLength = 0, int Tiles = 1, int Columns = 0, int Rows = 0, bool Palette = false)
{
    public string FileName => PackedLength switch
    {
        0 when Palette => $"palettes/{Offset:X6}.png",
        0 => $"graphics/rom/{Offset:X6}.png",
        _ => $"graphics/compressed/{Offset:X6}.png"
    };

    public int Width => Rows switch { _ when Palette => 16, 0 => Math.Min(16, Tiles) * 8, _ => Tiles / Rows * 8 };
    public int Height => Rows switch { _ when Palette => 1, 0 => (Tiles + 15) / 16 * 8, _ => Rows * 8 };

    public int Pixel(int index)
    {
        var tile = index / 32;
        var column = Rows switch { 0 => tile % 16, _ => tile / Rows };
        var row = Rows switch { 0 => tile / 16, _ => tile % Rows };
        return (row * 8 + index % 32 / 4) * Width + column * 8 + index % 4 * 2;
    }
}

public sealed class CartridgeGraphics
{
    private readonly WordLz codec = new();

    private byte[] Unpack(byte[] image, GraphicSource source) => source.PackedLength switch
    {
        0 => image.AsSpan(source.Offset, 32).ToArray(),
        _ => codec.Decode(image, source.Offset, source.PackedLength)
    };

    public void Export(byte[] image, string root, GraphicSource source)
    {
        var path = Path.Combine(root, source.FileName);
        if (File.Exists(path))
        {
            return;
        }
        var data = Unpack(image, source);
        if (source.Palette)
        {
            var colors = new int[16];
            for (var index = 0; index < colors.Length; index++)
            {
                var value = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(index * 2));
                colors[index] = (((value >> 1) & 7) << 16 | ((value >> 5) & 7) << 8 | ((value >> 9) & 7)) * 34;
            }
            var line = Enumerable.Range(0, 16).Select(index => (byte)index).ToArray();
            new IndexedPngWriter().Write(path, 16, 1, line, colors, transparent: false);
            return;
        }
        var pixels = new byte[source.Width * source.Height];
        for (var index = 0; index < data.Length; index++)
        {
            var pixel = source.Pixel(index);
            pixels[pixel] = (byte)(data[index] >> 4);
            pixels[pixel + 1] = (byte)(data[index] & 15);
        }
        var preview = Enumerable.Range(0, 16).Select(ink => ink * 0x111111).ToArray();
        new IndexedPngWriter().Write(path, source.Width, source.Height, pixels, preview);
    }

    private void PackColors(IndexedPng png, Span<byte> result)
    {
        if (png.Indices.Any(index => index >= png.Palette.Length || index > 15))
        {
            throw new InvalidDataException("Expected 16 x 1 indexed colors.");
        }
        for (var index = 0; index < 16; index++)
        {
            var color = png.Palette[png.Indices[index]];
            var word = result.Slice(index * 2, 2);
            var packed = BinaryPrimitives.ReadUInt16BigEndian(word) & 0xF111;
            for (var channel = 0; channel < 3; channel++)
            {
                var level = (color >> (16 - channel * 8)) & 255;
                if (level % 34 != 0)
                {
                    throw new InvalidDataException($"Color {index} requires RGB levels in steps of 34 up to 238.");
                }
                packed |= (level / 34) << (1 + channel * 4);
            }
            BinaryPrimitives.WriteUInt16BigEndian(word, (ushort)packed);
        }
    }

    public byte[] Apply(byte[] image, string root, IReadOnlyList<GraphicSource> sources)
    {
        var result = image.ToArray();
        var end = 0;
        foreach (var source in sources.OrderBy(item => item.Offset))
        {
            var length = source.PackedLength switch { 0 => 32, _ => source.PackedLength };
            if (source.Offset < end || length < 1 || source.Offset > image.Length - length)
            {
                throw new InvalidDataException($"{source.FileName} has overlapping or out-of-range cartridge bytes.");
            }
            end = source.Offset + length;
            var path = Path.Combine(root, source.FileName);
            if (!File.Exists(path))
            {
                continue;
            }
            try
            {
                var png = new IndexedPngReader().Read(path, (source.Width, source.Height));
                if (source.Palette)
                {
                    PackColors(png, result.AsSpan(source.Offset, 32));
                    continue;
                }
                if (png.Indices.Any(ink => ink > 15))
                {
                    throw new InvalidDataException($"Expected {source.Width} x {source.Height} indexed pixels in 0..15.");
                }
                if (source.Rows == 0 && source.Tiles > 16 && source.Tiles % 16 != 0)
                {
                    var used = source.Tiles % 16 * 8;
                    for (var row = source.Height - 8; row < source.Height; row++)
                    {
                        if (png.Indices.AsSpan(row * source.Width + used, source.Width - used).ContainsAnyExcept((byte)0))
                        {
                            throw new InvalidDataException("Keep unused tile padding at index zero.");
                        }
                    }
                }
                var data = Unpack(image, source);
                var changed = false;
                for (var index = 0; index < data.Length; index++)
                {
                    var pixel = source.Pixel(index);
                    var value = (byte)((png.Indices[pixel] << 4) | png.Indices[pixel + 1]);
                    changed |= data[index] != value;
                    data[index] = value;
                }
                if (!changed)
                {
                    continue;
                }
                if (source.PackedLength > 0)
                {
                    var encoded = codec.Encode(data, image.AsSpan(source.Offset, source.PackedLength));
                    if (encoded.Length > source.PackedLength)
                    {
                        throw new InvalidDataException($"Needs {encoded.Length} bytes, only {source.PackedLength} verified. Cannot relocate.");
                    }
                    if (!codec.Decode(encoded, 0, encoded.Length).SequenceEqual(data))
                    {
                        throw new InvalidDataException("Recompression did not round trip.");
                    }
                    data = encoded;
                }
                data.CopyTo(result, source.Offset);
            }
            catch (InvalidDataException error)
            {
                throw new InvalidDataException($"{path} refused. {error.Message}", error);
            }
        }
        return result;
    }
}
