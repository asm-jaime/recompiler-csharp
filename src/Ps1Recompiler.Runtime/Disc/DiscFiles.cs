using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Ps1Recompiler.Runtime.Disc;

public sealed record DiscFile(string Path, int Sector, int Length);

public sealed class DiscFiles
{
    private const int UserDataSize = 2048;
    private readonly IDiscImage disc;
    private readonly byte[] sector = new byte[RawDisc.SectorSize];
    private readonly List<DiscFile> files = [];

    public DiscFiles(IDiscImage disc)
    {
        this.disc = disc;
        var volume = Read(16, UserDataSize);
        if (!volume.AsSpan(1, 5).SequenceEqual("CD001"u8))
        {
            throw new InvalidDataException("The disc has no ISO 9660 volume.");
        }

        ReadFolder("", BinaryPrimitives.ReadInt32LittleEndian(volume.AsSpan(158)), BinaryPrimitives.ReadInt32LittleEndian(volume.AsSpan(166)), 0);
    }

    public IReadOnlyList<DiscFile> Files => files;

    public DiscFile? Find(string path)
    {
        var name = path.Replace('\\', '/').TrimStart('/');
        return files.FirstOrDefault(file => file.Path.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public byte[] Read(DiscFile file)
    {
        return Read(file.Sector, file.Length);
    }

    public string BootPath()
    {
        if (Find("SYSTEM.CNF") is { } settings)
        {
            var text = Encoding.ASCII.GetString(Read(settings));
            var match = Regex.Match(text, "BOOT\\s*=\\s*cdrom:[\\\\/]*([^;\\s]+)", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                return match.Groups[1].Value.Replace('\\', '/');
            }
        }

        if (Find("PSX.EXE") is { } program)
        {
            return program.Path;
        }

        throw new InvalidDataException("The disc has no SYSTEM.CNF boot entry and no PSX.EXE.");
    }

    private byte[] Read(int start, int length)
    {
        var data = new byte[length];
        for (var offset = 0; offset < length; offset += UserDataSize)
        {
            disc.ReadSector(start + offset / UserDataSize, sector);
            var from = 24;
            if (sector[15] == 1)
            {
                from = 16;
            }

            sector.AsSpan(from, Math.Min(UserDataSize, length - offset)).CopyTo(data.AsSpan(offset));
        }

        return data;
    }

    private void ReadFolder(string prefix, int start, int length, int depth)
    {
        if (depth > 8 || length is <= 0 or > 1 << 22)
        {
            return;
        }

        var data = Read(start, length);
        var offset = 0;
        while (offset < length)
        {
            var size = data[offset];
            if (size == 0)
            {
                offset = (offset / UserDataSize + 1) * UserDataSize;
                continue;
            }

            var nameLength = data[offset + 32];
            var name = Encoding.ASCII.GetString(data, offset + 33, nameLength).Split(';')[0];
            var first = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 2));
            var bytes = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 10));
            var isFolder = (data[offset + 25] & 2) != 0;
            offset += size;
            if (nameLength == 1 && name[0] < 2)
            {
                continue;
            }

            if (isFolder)
            {
                ReadFolder($"{prefix}{name}/", first, bytes, depth + 1);
                continue;
            }

            files.Add(new DiscFile(prefix + name, first, bytes));
        }
    }
}
