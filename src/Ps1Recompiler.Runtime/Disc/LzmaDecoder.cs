namespace Ps1Recompiler.Runtime.Disc;

public sealed class LzmaDecoder
{
    private const int LiteralContextBits = 3;
    private const int PositionMask = 3;
    private const int States = 12;
    private readonly ushort[] literals = Probabilities(0x300 << LiteralContextBits);
    private readonly ushort[] isMatch = Probabilities(States << 4);
    private readonly ushort[] isRepeat = Probabilities(States);
    private readonly ushort[] isRepeatFirst = Probabilities(States);
    private readonly ushort[] isRepeatSecond = Probabilities(States);
    private readonly ushort[] isRepeatThird = Probabilities(States);
    private readonly ushort[] isRepeatLong = Probabilities(States << 4);
    private readonly ushort[] distanceSlots = Probabilities(4 << 6);
    private readonly ushort[] distances = Probabilities(128);
    private readonly ushort[] distanceAlign = Probabilities(16);
    private readonly LengthModel matchLengths = new();
    private readonly LengthModel repeatLengths = new();

    private sealed class LengthModel
    {
        public readonly ushort[] Choice = Probabilities(2);
        public readonly ushort[] Low = Probabilities(16 << 3);
        public readonly ushort[] Middle = Probabilities(16 << 3);
        public readonly ushort[] High = Probabilities(256);
    }

    private ref struct RangeInput(ReadOnlySpan<byte> source)
    {
        private readonly ReadOnlySpan<byte> source = source;
        private int position = 1;
        private uint range = 0xFFFFFFFF;
        private uint code = 0;

        public void Start()
        {
            for (var index = 0; index < 4; index++)
            {
                code = code << 8 | Next();
            }
        }

        public int Bit(ref ushort probability)
        {
            var bound = (range >> 11) * probability;
            int bit;
            if (code < bound)
            {
                range = bound;
                probability += (ushort)(2048 - probability >> 5);
                bit = 0;
            }
            else
            {
                range -= bound;
                code -= bound;
                probability -= (ushort)(probability >> 5);
                bit = 1;
            }

            Normalize();
            return bit;
        }

        public uint Direct(int count)
        {
            var value = 0u;
            for (; count > 0; count--)
            {
                range >>= 1;
                value <<= 1;
                if (code >= range)
                {
                    code -= range;
                    value |= 1;
                }

                Normalize();
            }

            return value;
        }

        public int Tree(Span<ushort> probabilities, int bits)
        {
            var node = 1;
            for (var index = 0; index < bits; index++)
            {
                node = node << 1 | Bit(ref probabilities[node]);
            }

            return node - (1 << bits);
        }

        public int ReverseTree(Span<ushort> probabilities, int offset, int bits)
        {
            var node = 1;
            var value = 0;
            for (var index = 0; index < bits; index++)
            {
                var bit = Bit(ref probabilities[offset + node]);
                node = node << 1 | bit;
                value |= bit << index;
            }

            return value;
        }

        private void Normalize()
        {
            if (range < 1 << 24)
            {
                range <<= 8;
                code = code << 8 | Next();
            }
        }

        private uint Next()
        {
            if (position >= source.Length)
            {
                position++;
                return 0;
            }

            return source[position++];
        }
    }

    private static ushort[] Probabilities(int count)
    {
        var values = new ushort[count];
        Array.Fill(values, (ushort)1024);
        return values;
    }

    public void Decode(ReadOnlySpan<byte> source, Span<byte> output)
    {
        var input = new RangeInput(source);
        input.Start();
        var state = 0;
        Span<int> repeats = stackalloc int[4];
        repeats.Clear();
        var position = 0;
        while (position < output.Length)
        {
            var context = position & PositionMask;
            if (input.Bit(ref isMatch[(state << 4) + context]) == 0)
            {
                Literal(ref input, output, position, state, repeats[0]);
                position++;
                state = state switch
                {
                    < 4 => 0,
                    < 10 => state - 3,
                    _ => state - 6
                };
                continue;
            }

            int length;
            if (input.Bit(ref isRepeat[state]) == 0)
            {
                repeats[3] = repeats[2];
                repeats[2] = repeats[1];
                repeats[1] = repeats[0];
                length = Length(ref input, matchLengths, context);
                repeats[0] = Distance(ref input, length);
                if (repeats[0] == -1)
                {
                    return;
                }

                state = AfterMatch(state, 7, 10);
            }
            else
            {
                if (input.Bit(ref isRepeatFirst[state]) == 0)
                {
                    if (input.Bit(ref isRepeatLong[(state << 4) + context]) == 0)
                    {
                        output[position] = output[position - repeats[0] - 1];
                        position++;
                        state = AfterMatch(state, 9, 11);
                        continue;
                    }
                }
                else
                {
                    var selected = 1;
                    if (input.Bit(ref isRepeatSecond[state]) != 0)
                    {
                        selected = 2 + input.Bit(ref isRepeatThird[state]);
                    }

                    var distance = repeats[selected];
                    for (; selected > 0; selected--)
                    {
                        repeats[selected] = repeats[selected - 1];
                    }

                    repeats[0] = distance;
                }

                length = Length(ref input, repeatLengths, context);
                state = AfterMatch(state, 8, 11);
            }

            var from = position - repeats[0] - 1;
            if (from < 0)
            {
                throw new InvalidDataException("The LZMA data refers to bytes before the start of the hunk.");
            }

            for (length += 2; length > 0 && position < output.Length; length--)
            {
                output[position++] = output[from++];
            }
        }
    }

    private int AfterMatch(int state, int afterLiteral, int afterMatch)
    {
        if (state < 7)
        {
            return afterLiteral;
        }

        return afterMatch;
    }

    private void Literal(ref RangeInput input, Span<byte> output, int position, int state, int repeat)
    {
        var previous = 0;
        if (position > 0)
        {
            previous = output[position - 1];
        }

        var model = literals.AsSpan(0x300 * (previous >> 8 - LiteralContextBits), 0x300);
        var symbol = 1;
        if (state >= 7)
        {
            var match = (int)output[position - repeat - 1];
            while (symbol < 0x100)
            {
                var expected = match >> 7 & 1;
                match <<= 1;
                var bit = input.Bit(ref model[(1 + expected << 8) + symbol]);
                symbol = symbol << 1 | bit;
                if (bit != expected)
                {
                    break;
                }
            }
        }

        while (symbol < 0x100)
        {
            symbol = symbol << 1 | input.Bit(ref model[symbol]);
        }

        output[position] = (byte)symbol;
    }

    private int Length(ref RangeInput input, LengthModel model, int context)
    {
        if (input.Bit(ref model.Choice[0]) == 0)
        {
            return input.Tree(model.Low.AsSpan(context << 3, 8), 3);
        }

        if (input.Bit(ref model.Choice[1]) == 0)
        {
            return 8 + input.Tree(model.Middle.AsSpan(context << 3, 8), 3);
        }

        return 16 + input.Tree(model.High, 8);
    }

    private int Distance(ref RangeInput input, int length)
    {
        var slot = input.Tree(distanceSlots.AsSpan(Math.Min(length, 3) << 6, 64), 6);
        if (slot < 4)
        {
            return slot;
        }

        var directBits = (slot >> 1) - 1;
        var distance = (2 | slot & 1) << directBits;
        if (slot < 14)
        {
            return distance + input.ReverseTree(distances, distance - slot, directBits);
        }

        distance += (int)(input.Direct(directBits - 4) << 4);
        return distance + input.ReverseTree(distanceAlign, 0, 4);
    }
}
