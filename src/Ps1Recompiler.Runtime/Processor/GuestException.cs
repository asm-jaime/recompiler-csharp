namespace Ps1Recompiler.Runtime.Processor;

public sealed class GuestException(uint vector) : Exception
{
    public uint Vector => vector;
}
