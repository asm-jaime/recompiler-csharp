namespace Ps1Recompiler.Runtime.Disc;

public sealed class ChdHuffman
{
    private readonly Dictionary<(int Length, uint Code), int> codes = [];
    private readonly int maximum;

    public ChdHuffman(BigEndianBits bits, int count, int maximum)
    {
        this.maximum = maximum;
        var width = maximum switch
        {
            >= 16 => 5,
            >= 8 => 4,
            _ => 3
        };
        var lengths = new int[count];
        for (var index = 0; index < count;)
        {
            var length = (int)bits.Read(width);
            var repeat = 1;
            if (length == 1)
            {
                length = (int)bits.Read(width);
                if (length != 1)
                {
                    repeat = (int)bits.Read(width) + 3;
                }
            }

            for (; repeat > 0 && index < count; repeat--)
            {
                lengths[index++] = length;
            }
        }

        var next = new uint[33];
        var start = 0u;
        for (var length = 32; length > 0; length--)
        {
            var following = start + (uint)lengths.Count(value => value == length) >> 1;
            next[length] = start;
            start = following;
        }

        for (var index = 0; index < count; index++)
        {
            if (lengths[index] > 0)
            {
                codes[(lengths[index], next[lengths[index]]++)] = index;
            }
        }
    }

    public int Decode(BigEndianBits bits)
    {
        var code = 0u;
        for (var length = 1; length <= maximum; length++)
        {
            code = code << 1 | bits.Read(1);
            if (codes.TryGetValue((length, code), out var value))
            {
                return value;
            }
        }

        throw new InvalidDataException("The CHD map contains an invalid code.");
    }
}
