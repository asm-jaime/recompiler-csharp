using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GenesisRecompiler.Host;
using Ps1Recompiler.Runtime.Hardware;

namespace Ps1Recompiler.Host;

public sealed class PngWriter
{
    private readonly PngChecksum checksum = new();

    public void Write(VideoFrame frame, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, frame.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), frame.Height);
        header[8] = 8;
        header[9] = 2;
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, true))
        {
            for (var row = 0; row < frame.Height; row++)
            {
                zlib.WriteByte(0);
                zlib.Write(frame.Rgb, row * frame.Width * 3, frame.Width * 3);
            }
        }

        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", []);
    }

    private void Chunk(Stream file, string type, byte[] data)
    {
        var number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        file.Write(number);
        var name = Encoding.ASCII.GetBytes(type);
        file.Write(name);
        file.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, checksum.Compute(name, data));
        file.Write(number);
    }
}
