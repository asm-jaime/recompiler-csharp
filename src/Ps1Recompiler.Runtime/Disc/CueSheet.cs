using System.Text.RegularExpressions;

namespace Ps1Recompiler.Runtime.Disc;

public sealed class CueSheet
{
    private sealed class Entry
    {
        public int File;
        public int Number;
        public string Mode = "";
        public int Pregap;
        public int First = -1;
        public int Start;
    }

    public IDiscImage Open(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var streams = new List<Stream>();
        var entries = new List<Entry>();
        foreach (var line in File.ReadLines(path))
        {
            var text = line.Trim();
            if (Regex.Match(text, "^FILE\\s+(?:\"(.+)\"|(\\S+))\\s+\\S+$", RegexOptions.IgnoreCase) is { Success: true } file)
            {
                streams.Add(File.OpenRead(FindTrack(folder, file.Groups[1].Value + file.Groups[2].Value)));
            }
            else if (Regex.Match(text, "^TRACK\\s+(\\d+)\\s+(\\S+)", RegexOptions.IgnoreCase) is { Success: true } track)
            {
                entries.Add(new Entry { File = streams.Count - 1, Number = int.Parse(track.Groups[1].Value), Mode = track.Groups[2].Value.ToUpperInvariant() });
            }
            else if (Regex.Match(text, "^PREGAP\\s+(\\S+)", RegexOptions.IgnoreCase) is { Success: true } pregap)
            {
                entries[^1].Pregap = Position(pregap.Groups[1].Value);
            }
            else if (Regex.Match(text, "^INDEX\\s+(\\d+)\\s+(\\S+)", RegexOptions.IgnoreCase) is { Success: true } index)
            {
                var position = Position(index.Groups[2].Value);
                if (entries[^1].First < 0)
                {
                    entries[^1].First = position;
                }

                if (int.Parse(index.Groups[1].Value) == 1)
                {
                    entries[^1].Start = position;
                }
            }
        }

        if (entries.Count == 0)
        {
            throw new InvalidDataException("The CUE sheet does not list a track.");
        }

        return new RawDisc([.. streams], Extents(entries, streams, out var tracks), tracks);
    }

    private DiscExtent[] Extents(List<Entry> entries, List<Stream> streams, out DiscTrack[] tracks)
    {
        var extents = new List<DiscExtent>();
        var result = new List<DiscTrack>();
        var sector = 0;
        var offset = 0L;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var size = RawDisc.SectorSize;
            if (entry.Mode.EndsWith("2048"))
            {
                size = 2048;
            }

            if (index == 0 || entries[index - 1].File != entry.File)
            {
                offset = 0;
            }

            var length = (int)((streams[entry.File].Length - offset) / size);
            if (index + 1 < entries.Count && entries[index + 1].File == entry.File)
            {
                length = entries[index + 1].First - entry.First;
            }

            sector += entry.Pregap;
            extents.Add(new DiscExtent(sector, length, entry.File, offset, size));
            var lead = entry.Start - entry.First;
            result.Add(new DiscTrack(entry.Number, entry.Mode == "AUDIO", sector + lead, length - lead));
            sector += length;
            offset += (long)length * size;
        }

        tracks = [.. result];
        return [.. extents];
    }

    private int Position(string text)
    {
        var parts = text.Split(':');
        return (int.Parse(parts[0]) * 60 + int.Parse(parts[1])) * 75 + int.Parse(parts[2]);
    }

    private string FindTrack(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        if (File.Exists(path))
        {
            return path;
        }

        return Directory.EnumerateFiles(folder).FirstOrDefault(found => Path.GetFileName(found).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? path;
    }
}
