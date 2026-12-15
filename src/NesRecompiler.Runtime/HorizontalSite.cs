namespace NesRecompiler.Runtime;

public enum MovementHeading { Unknown, None, Up, Down, Left, Right }

public sealed record HorizontalSite(string Target, int Offset, int Pc, int Selector, int[] Slots,
    int Column, int Row, int ProposedRow, int Heading, Func<byte, MovementHeading> Decode,
    Func<byte, byte, bool, byte>? Choose = null)
{
    public byte Commit(byte currentX, byte proposedX, bool allowed)
    {
        if (Choose is not null)
        {
            return Choose(currentX, proposedX, allowed);
        }
        if (!allowed)
        {
            return currentX;
        }
        return proposedX;
    }
}
