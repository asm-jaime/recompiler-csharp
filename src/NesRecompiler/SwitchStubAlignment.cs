namespace NesRecompiler;

internal sealed class SwitchStubAlignment
{
    private const int PageSize = 32768;

    public int Restore(Span<byte> data, int programSize)
    {
        if (programSize < 4 * PageSize || data is not [0x4C, var entry, 0x80, 0xEA, 0xEA, 0xEA, ..] ||
            data[entry..] is not [0xA0, 0, 0x91, _, ..])
        {
            return -1;
        }
        var shifted = -1;
        for (var offset = PageSize; offset < programSize; offset += PageSize)
        {
            if (shifted < 0 && MatchesStub(data, offset, entry))
            {
                continue;
            }
            if (!MatchesStub(data, offset - 1, entry) ||
                !data.Slice(offset + PageSize - 7, 2).SequenceEqual(data.Slice(PageSize - 6, 2)) ||
                !data.Slice(offset + PageSize - 3, 2).SequenceEqual(data.Slice(PageSize - 2, 2)))
            {
                throw new InvalidDataException("Inconsistent switch addresses in a short collection.");
            }
            if (shifted < 0)
            {
                shifted = offset;
            }
        }
        if (shifted < 0)
        {
            return -1;
        }
        if (shifted < PageSize * 2 || shifted + 2 * PageSize > programSize)
        {
            throw new InvalidDataException("Insufficient switch addresses to realign the collection.");
        }
        data[(shifted - 1)..^1].CopyTo(data[shifted..]);
        return shifted / PageSize - 1;
    }

    private bool MatchesStub(ReadOnlySpan<byte> data, int offset, int entry) =>
        data.Slice(offset, 6).SequenceEqual(data[..6]) &&
        data.Slice(offset + entry, 4).SequenceEqual(data.Slice(entry, 4));
}
