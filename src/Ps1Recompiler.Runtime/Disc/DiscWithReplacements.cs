namespace Ps1Recompiler.Runtime.Disc;

public sealed class DiscWithReplacements : IDiscImage
{
    private const int UserDataSize = 2048;
    private readonly IDiscImage disc;
    private readonly Dictionary<int, (byte[] Data, int Offset)> sectors = [];

    public DiscWithReplacements(IDiscImage disc, string folder)
    {
        this.disc = disc;
        var files = new DiscFiles(disc);
        var names = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetRelativePath(folder, path).Replace('\\', '/');
            if (files.Find(name) is not { } file)
            {
                throw new InvalidDataException($"The disc has no file named {name}.");
            }

            var data = File.ReadAllBytes(path);
            if (data.Length != file.Length)
            {
                throw new InvalidDataException($"{name} must stay {file.Length} bytes long and has {data.Length}.");
            }

            if (data.AsSpan().SequenceEqual(files.Read(file)))
            {
                continue;
            }

            names.Add(name);
            for (var offset = 0; offset < data.Length; offset += UserDataSize)
            {
                sectors[file.Sector + offset / UserDataSize] = (data, offset);
            }
        }

        Replaced = names;
    }

    public IReadOnlyList<string> Replaced { get; }

    public IReadOnlyList<DiscTrack> Tracks => disc.Tracks;

    public int SectorCount => disc.SectorCount;

    public void ReadSector(int sector, Span<byte> destination)
    {
        disc.ReadSector(sector, destination);
        if (sectors.TryGetValue(sector, out var replacement))
        {
            var length = Math.Min(UserDataSize, replacement.Data.Length - replacement.Offset);
            replacement.Data.AsSpan(replacement.Offset, length).CopyTo(destination[24..]);
        }
    }

    public void Dispose()
    {
        disc.Dispose();
    }
}
