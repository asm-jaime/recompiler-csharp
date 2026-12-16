namespace NesRecompiler.Runtime;

public sealed partial class RecompiledMachine
{
    public ReadOnlySpan<byte> VideoBytesFrom(ushort address) => ExecutableRamFrom(address);

    public bool MatchesVideoTransfer(ushort start, ReadOnlySpan<byte> template, ReadOnlySpan<ushort> loads)
    {
        var bytes = VideoBytesFrom(start);
        if (bytes.Length < template.Length)
        {
            return false;
        }
        var from = 0;
        foreach (var load in loads)
        {
            var operand = load - start + 1;
            if (!bytes[from..operand].SequenceEqual(template[from..operand]))
            {
                return false;
            }
            from = operand + 1;
        }
        return bytes[from..template.Length].SequenceEqual(template[from..]);
    }

    public void ReportVideoTransfer(ushort pc, string name)
    {
        RuleCompleted?.Invoke(new RuleVisit(pc, -1, name, "RAM video transfer"));
    }
}
