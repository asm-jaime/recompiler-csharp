namespace GenesisRecompiler.Runtime;

public sealed class RecompiledAddressError(string message) : Exception(message)
{
    public uint? DataAddress { get; init; }
    public bool Writing { get; init; }
}
