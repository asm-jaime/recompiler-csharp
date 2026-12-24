namespace Ps1Recompiler.Runtime.Disc;

public interface IDiscImage : IDisposable
{
    IReadOnlyList<DiscTrack> Tracks { get; }

    int SectorCount { get; }

    void ReadSector(int sector, Span<byte> destination);
}
