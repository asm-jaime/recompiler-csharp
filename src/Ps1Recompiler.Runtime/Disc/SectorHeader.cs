namespace Ps1Recompiler.Runtime.Disc;

public sealed class SectorHeader
{
    private const int LeadIn = 150;

    public void Write(int sector, Span<byte> destination)
    {
        destination[..12].Fill(0xFF);
        destination[0] = 0;
        destination[11] = 0;
        var position = sector + LeadIn;
        destination[12] = ToBcd(position / (75 * 60));
        destination[13] = ToBcd(position / 75 % 60);
        destination[14] = ToBcd(position % 75);
        destination[15] = 2;
        destination[18] = 8;
        destination[22] = 8;
    }

    public byte ToBcd(int value)
    {
        return (byte)(value / 10 * 16 + value % 10);
    }

    public int FromBcd(byte value)
    {
        return (value >> 4) * 10 + (value & 15);
    }
}
