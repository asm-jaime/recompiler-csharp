using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Ps1Recompiler.Runtime.Disc;

public sealed class ChdDisc : IDiscImage
{
    private const int StoredSectorSize = 2448;
    private const int SubcodeSize = 96;
    private readonly Stream stream;
    private readonly string[] codecs = new string[4];
    private readonly ChdHunk[] hunks;
    private readonly int hunkSize;
    private readonly List<(DiscTrack Track, int First, int Length, int Stored)> layout = [];
    private readonly Dictionary<int, byte[]> cache = [];
    private readonly Queue<int> recent = [];

    public ChdDisc(Stream stream)
    {
        this.stream = stream;
        var header = ReadAt(0, 124);
        var version = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12));
        if (version != 5)
        {
            throw new NotSupportedException($"CHD version {version} is not supported. Convert the image to version 5 with chdman copy.");
        }

        for (var index = 0; index < codecs.Length; index++)
        {
            codecs[index] = Encoding.ASCII.GetString(header, 16 + index * 4, 4).Trim('\0');
        }

        var logicalSize = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32));
        var mapOffset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(40));
        var metadataOffset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(48));
        hunkSize = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(56));
        if (hunkSize <= 0 || hunkSize % StoredSectorSize != 0)
        {
            throw new InvalidDataException("The CHD file does not contain a CD image.");
        }

        var count = (int)((logicalSize + hunkSize - 1) / hunkSize);
        hunks = new ChdMap().Read(ReadAt, mapOffset, count, hunkSize, codecs[0].Length > 0);
        ReadTracks(metadataOffset);
    }

    public IReadOnlyList<DiscTrack> Tracks => [.. layout.Select(entry => entry.Track)];

    public int SectorCount { get; private set; }

    public void ReadSector(int sector, Span<byte> destination)
    {
        destination.Clear();
        foreach (var (track, first, length, stored) in layout)
        {
            if (sector < first || sector >= first + length)
            {
                continue;
            }

            var position = stored + sector - first;
            var sectorsPerHunk = hunkSize / StoredSectorSize;
            var hunk = ReadHunk(position / sectorsPerHunk);
            hunk.AsSpan(position % sectorsPerHunk * StoredSectorSize, RawDisc.SectorSize).CopyTo(destination);
            if (track.IsAudio)
            {
                for (var index = 0; index < RawDisc.SectorSize; index += 2)
                {
                    (destination[index], destination[index + 1]) = (destination[index + 1], destination[index]);
                }
            }

            return;
        }
    }

    public void Dispose()
    {
        stream.Dispose();
    }

    private byte[] ReadAt(long offset, int length)
    {
        var data = new byte[length];
        stream.Position = offset;
        stream.ReadExactly(data);
        return data;
    }

    private void ReadTracks(long offset)
    {
        var sector = 0;
        var stored = 0;
        while (offset != 0)
        {
            var header = ReadAt(offset, 16);
            var tag = Encoding.ASCII.GetString(header, 0, 4);
            var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4)) & 0xFFFFFF;
            if (tag is "CHT2" or "CHTR")
            {
                var text = Encoding.ASCII.GetString(ReadAt(offset + 16, length)).TrimEnd('\0');
                var frames = Number(text, "FRAMES");
                var pregap = Number(text, "PREGAP");
                var type = Regex.Match(text, "TYPE:(\\S+)").Groups[1].Value;
                if (type is not ("AUDIO" or "MODE2_RAW" or "MODE1_RAW"))
                {
                    throw new NotSupportedException($"CHD track type {type} is not supported.");
                }

                var included = text.Contains("PGTYPE:V");
                if (!included && layout.Count > 0)
                {
                    sector += pregap;
                    pregap = 0;
                }

                if (!included)
                {
                    pregap = 0;
                }

                var track = new DiscTrack(Number(text, "TRACK"), type == "AUDIO", sector + pregap, frames - pregap);
                layout.Add((track, sector, frames, stored));
                sector += frames;
                stored += (frames + 3) / 4 * 4;
            }

            offset = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8));
        }

        if (layout.Count == 0)
        {
            throw new InvalidDataException("The CHD file does not describe a CD track.");
        }

        SectorCount = sector;
    }

    private int Number(string text, string name)
    {
        var match = Regex.Match(text, $"\\b{name}:(\\d+)");
        if (!match.Success)
        {
            return 0;
        }

        return int.Parse(match.Groups[1].Value);
    }

    private byte[] ReadHunk(int index)
    {
        if (cache.TryGetValue(index, out var found))
        {
            return found;
        }

        var data = Decompress(index);
        cache.Add(index, data);
        recent.Enqueue(index);
        if (recent.Count > 64)
        {
            cache.Remove(recent.Dequeue());
        }

        return data;
    }

    private byte[] Decompress(int index)
    {
        var hunk = hunks[index];
        switch (hunk.Kind)
        {
            case ChdMap.Uncompressed:
                if (hunk.Offset == 0)
                {
                    return new byte[hunkSize];
                }

                return ReadAt(hunk.Offset, hunkSize);
            case ChdMap.SameFile:
                return ReadHunk((int)hunk.Offset);
            case < ChdMap.Uncompressed:
                return Decode(codecs[hunk.Kind], ReadAt(hunk.Offset, hunk.Length));
            default:
                throw new NotSupportedException("CHD files that depend on a parent image are not supported.");
        }
    }

    private byte[] Decode(string codec, byte[] source)
    {
        var frames = hunkSize / StoredSectorSize;
        var sectors = new byte[frames * RawDisc.SectorSize];
        var subcode = new byte[frames * SubcodeSize];
        var restored = 0;
        int subcodeStart;
        if (codec == "cdfl")
        {
            subcodeStart = new FlacDecoder(source).Decode(sectors);
        }
        else
        {
            restored = (frames + 7) / 8;
            var width = 2;
            if (hunkSize >= 65536)
            {
                width = 3;
            }

            var length = 0;
            for (var index = 0; index < width; index++)
            {
                length = length << 8 | source[restored + index];
            }

            var start = restored + width;
            subcodeStart = start + length;
            switch (codec)
            {
                case "cdlz":
                    new LzmaDecoder().Decode(source.AsSpan(start, length), sectors);
                    break;
                case "cdzl":
                    Inflate(source, start, length, sectors);
                    break;
                default:
                    throw new NotSupportedException($"CHD codec {codec} is not supported. Recompress the image with chdman copy -c cdlz,cdzl,cdfl.");
            }
        }

        Inflate(source, subcodeStart, source.Length - subcodeStart, subcode);
        var result = new byte[hunkSize];
        for (var frame = 0; frame < frames; frame++)
        {
            var target = result.AsSpan(frame * StoredSectorSize);
            sectors.AsSpan(frame * RawDisc.SectorSize, RawDisc.SectorSize).CopyTo(target);
            subcode.AsSpan(frame * SubcodeSize, SubcodeSize).CopyTo(target[RawDisc.SectorSize..]);
            if (restored > 0 && (source[frame / 8] >> frame % 8 & 1) != 0)
            {
                target[..12].Fill(0xFF);
                target[0] = 0;
                target[11] = 0;
            }
        }

        return result;
    }

    private void Inflate(byte[] source, int start, int length, byte[] destination)
    {
        using var input = new DeflateStream(new MemoryStream(source, start, length), CompressionMode.Decompress);
        input.ReadAtLeast(destination, destination.Length, false);
    }
}
