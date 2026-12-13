using System.Buffers.Binary;
using System.IO.Compression;

namespace NesRecompiler.Host;

public sealed class TileSheet
{
    private const int Size = 64;
    private readonly byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public byte[] Unpack(ReadOnlySpan<byte> bank)
    {
        var pixels = new byte[Size * Size];
        for (var index = 0; index < pixels.Length; index++)
        {
            var row = PatternRow(index);
            var shift = 7 - (index & 7);
            pixels[index] = (byte)(((bank[row] >> shift) & 1) | (((bank[row + 8] >> shift) & 1) << 1));
        }
        return pixels;
    }

    public byte[] Pack(ReadOnlySpan<byte> pixels)
    {
        var bank = new byte[1024];
        for (var index = 0; index < pixels.Length; index++)
        {
            var row = PatternRow(index);
            var shift = 7 - (index & 7);
            bank[row] |= (byte)((pixels[index] & 1) << shift);
            bank[row + 8] |= (byte)((pixels[index] >> 1) << shift);
        }
        return bank;
    }

    private int PatternRow(int index)
    {
        var y = index / Size;
        var tile = (y / 8) * 8 + (index % Size) / 8;
        return tile * 16 + y % 8;
    }

    public void Write(string path, byte[] pixels)
    {
        if (pixels.Length != Size * Size || pixels.Any(pixel => pixel > 3))
        {
            throw new InvalidDataException($"{path} needs 64 x 64 indices from 0 to 3.");
        }
        using var output = File.Create(path);
        output.Write(signature);
        Chunk(output, "IHDR"u8, [0, 0, 0, Size, 0, 0, 0, Size, 8, 3, 0, 0, 0]);
        Chunk(output, "PLTE"u8, [0, 0, 0, 50, 53, 83, 124, 168, 197, 255, 247, 205]);
        Chunk(output, "tRNS"u8, [0]);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
        {
            for (var row = 0; row < Size; row++)
            {
                zlib.WriteByte(0);
                zlib.Write(pixels.AsSpan(row * Size, Size));
            }
        }
        Chunk(output, "IDAT"u8, compressed.ToArray());
        Chunk(output, "IEND"u8, []);
    }

    private void Chunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        file.Write(word);
        file.Write(type);
        file.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(word, ~Crc(Crc(uint.MaxValue, type), data));
        file.Write(word);
    }

    private uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                var low = crc & 1;
                crc >>= 1;
                if (low != 0)
                {
                    crc ^= 0xEDB88320;
                }
            }
        }
        return crc;
    }

    public byte[] Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1024 * 1024)
            {
                throw new InvalidDataException("Sheet exceeds 1 MiB.");
            }
            return Decode(File.ReadAllBytes(path));
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException($"{path} — {error.Message}", error);
        }
    }

    private byte[] Decode(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith(signature))
        {
            throw new InvalidDataException("Expected a PNG signature.");
        }
        file = file[signature.Length..];
        using var compressed = new MemoryStream();
        var depth = 0;
        var paletteSize = 0;
        while (file.Length >= 12)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file);
            if (length < 0 || length > file.Length - 12 ||
                ~Crc(uint.MaxValue, file.Slice(4, length + 4)) != BinaryPrimitives.ReadUInt32BigEndian(file[(length + 8)..]))
            {
                throw new InvalidDataException("Damaged PNG chunk.");
            }
            var type = file.Slice(4, 4);
            var data = file.Slice(8, length);
            file = file[(12 + length)..];
            if (type.SequenceEqual("IHDR"u8))
            {
                if (length != 13 || BinaryPrimitives.ReadInt32BigEndian(data) != Size ||
                    BinaryPrimitives.ReadInt32BigEndian(data[4..]) != Size || data[8] is not (1 or 2 or 4 or 8) ||
                    !data[9..].SequenceEqual((ReadOnlySpan<byte>)[3, 0, 0, 0]))
                {
                    throw new InvalidDataException("Use a non-interlaced 64 x 64 indexed PNG.");
                }
                depth = data[8];
            }
            if (type.SequenceEqual("PLTE"u8))
            {
                paletteSize = length / 3;
            }
            if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(data);
            }
            if (type.SequenceEqual("IEND"u8) && depth > 0 && paletteSize > 0)
            {
                compressed.Position = 0;
                return ReadIndices(compressed, depth, paletteSize);
            }
        }
        throw new InvalidDataException("Incomplete indexed PNG.");
    }

    private byte[] ReadIndices(Stream compressed, int depth, int paletteSize)
    {
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        var pixels = new byte[Size * Size];
        var previous = new byte[1 + Size * depth / 8];
        var row = new byte[previous.Length];
        for (var y = 0; y < Size; y++)
        {
            var filter = zlib.ReadByte();
            zlib.ReadExactly(row.AsSpan(1));
            for (var i = 1; i < row.Length; i++)
            {
                var left = row[i - 1];
                var up = previous[i];
                var prediction = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, previous[i - 1]),
                    _ => throw new InvalidDataException("Invalid PNG filter.")
                };
                row[i] = (byte)(row[i] + prediction);
            }
            for (var x = 0; x < Size; x++)
            {
                var shift = 8 - depth - (x * depth % 8);
                var value = (row[1 + x * depth / 8] >> shift) & ((1 << depth) - 1);
                if (value > 3 || value >= paletteSize)
                {
                    throw new InvalidDataException($"Pixel ({x}, {y}) must use palette index 0 through 3.");
                }
                pixels[y * Size + x] = (byte)value;
            }
            (row, previous) = (previous, row);
        }
        if (zlib.ReadByte() != -1)
        {
            throw new InvalidDataException("Extra PNG rows.");
        }
        return pixels;
    }

    private int Paeth(int left, int up, int corner)
    {
        var prediction = left + up - corner;
        var a = Math.Abs(prediction - left);
        var b = Math.Abs(prediction - up);
        var c = Math.Abs(prediction - corner);
        if (a <= b && a <= c)
        {
            return left;
        }
        if (b <= c)
        {
            return up;
        }
        return corner;
    }
}
