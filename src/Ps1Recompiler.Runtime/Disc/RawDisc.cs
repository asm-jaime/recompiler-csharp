namespace Ps1Recompiler.Runtime.Disc;

public sealed class RawDisc : IDiscImage
{
    public const int SectorSize = 2352;
    private const int UserDataSize = 2048;
    private readonly Stream[] files;
    private readonly DiscExtent[] extents;

    public RawDisc(Stream stream)
    {
        files = [stream];
        var stored = SectorSize;
        Span<byte> start = stackalloc byte[12];
        stream.Position = 0;
        stream.ReadAtLeast(start, start.Length, false);
        if (start[0] != 0 || start[1] != 0xFF || start[11] != 0)
        {
            stored = UserDataSize;
        }

        if (stream.Length < stored * 17L)
        {
            throw new InvalidDataException("The disc image is too short to contain an ISO 9660 volume.");
        }

        SectorCount = (int)(stream.Length / stored);
        extents = [new DiscExtent(0, SectorCount, 0, 0, stored)];
        Tracks = [new DiscTrack(1, false, 0, SectorCount)];
    }

    internal RawDisc(Stream[] files, DiscExtent[] extents, DiscTrack[] tracks)
    {
        this.files = files;
        this.extents = extents;
        Tracks = tracks;
        SectorCount = extents[^1].Start + extents[^1].Length;
    }

    public IReadOnlyList<DiscTrack> Tracks { get; }

    public int SectorCount { get; }

    public void ReadSector(int sector, Span<byte> destination)
    {
        destination.Clear();
        foreach (var extent in extents)
        {
            if (sector < extent.Start || sector >= extent.Start + extent.Length)
            {
                continue;
            }

            var file = files[extent.File];
            file.Position = extent.Offset + (long)(sector - extent.Start) * extent.StoredSize;
            if (extent.StoredSize == SectorSize)
            {
                file.ReadAtLeast(destination[..SectorSize], SectorSize, false);
                return;
            }

            new SectorHeader().Write(sector, destination);
            file.ReadAtLeast(destination.Slice(24, UserDataSize), UserDataSize, false);
            return;
        }
    }

    public void Dispose()
    {
        foreach (var file in files)
        {
            file.Dispose();
        }
    }
}

internal sealed record DiscExtent(int Start, int Length, int File, long Offset, int StoredSize);
