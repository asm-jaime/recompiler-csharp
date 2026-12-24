using System.Buffers.Binary;

namespace Ps1Recompiler.Runtime.Disc;

public sealed record ChdHunk(int Kind, long Offset, int Length);

public sealed class ChdMap
{
    public const int Uncompressed = 4;
    public const int SameFile = 5;
    private const int Parent = 6;
    private const int RepeatSmall = 7;
    private const int RepeatLarge = 8;
    private const int SamePrevious = 9;
    private const int SameNext = 10;

    public ChdHunk[] Read(Func<long, int, byte[]> readAt, long offset, int count, int hunkSize, bool compressed)
    {
        var hunks = new ChdHunk[count];
        if (!compressed)
        {
            var plain = readAt(offset, count * 4);
            for (var index = 0; index < count; index++)
            {
                hunks[index] = new ChdHunk(Uncompressed, BinaryPrimitives.ReadUInt32BigEndian(plain.AsSpan(index * 4)) * (long)hunkSize, hunkSize);
            }

            return hunks;
        }

        var header = readAt(offset, 16);
        var bits = new BigEndianBits(readAt(offset + 16, BinaryPrimitives.ReadInt32BigEndian(header)));
        var position = (long)BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)) << 32 | BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(6));
        var lengthBits = header[12];
        var selfBits = header[13];
        var kinds = ReadKinds(bits, count);
        var same = 0L;
        for (var index = 0; index < count; index++)
        {
            switch (kinds[index])
            {
                case < Uncompressed:
                    var length = (int)bits.Read(lengthBits);
                    bits.Read(16);
                    hunks[index] = new ChdHunk(kinds[index], position, length);
                    position += length;
                    break;
                case Uncompressed:
                    bits.Read(16);
                    hunks[index] = new ChdHunk(Uncompressed, position, hunkSize);
                    position += hunkSize;
                    break;
                case SameFile:
                    same = bits.Read(selfBits);
                    hunks[index] = new ChdHunk(SameFile, same, hunkSize);
                    break;
                case SamePrevious:
                    hunks[index] = new ChdHunk(SameFile, same, hunkSize);
                    break;
                case SameNext:
                    same++;
                    hunks[index] = new ChdHunk(SameFile, same, hunkSize);
                    break;
                default:
                    throw new NotSupportedException("CHD files that depend on a parent image are not supported.");
            }
        }

        return hunks;
    }

    private int[] ReadKinds(BigEndianBits bits, int count)
    {
        var tree = new ChdHuffman(bits, 16, 8);
        var kinds = new int[count];
        var last = 0;
        var repeat = 0;
        for (var index = 0; index < count; index++)
        {
            if (repeat > 0)
            {
                kinds[index] = last;
                repeat--;
                continue;
            }

            var value = tree.Decode(bits);
            switch (value)
            {
                case RepeatSmall:
                    kinds[index] = last;
                    repeat = 2 + tree.Decode(bits);
                    break;
                case RepeatLarge:
                    kinds[index] = last;
                    repeat = 2 + 16 + (tree.Decode(bits) << 4);
                    repeat += tree.Decode(bits);
                    break;
                default:
                    last = value;
                    kinds[index] = value;
                    break;
            }
        }

        return kinds;
    }
}
