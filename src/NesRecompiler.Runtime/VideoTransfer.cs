namespace NesRecompiler.Runtime;

public sealed partial class DendyConsole
{
    internal ReadOnlySpan<byte> ExecutableRam => CanFetchProgramRam switch
    {
        true => ProgramRam.AsSpan(RamBase, 8192),
        false => []
    };
}

public sealed partial class RecompiledMachine
{
    public ReadOnlySpan<byte> VideoBytesFrom(ushort address)
    {
        if (address is >= 0x6000 and < 0x8000 && console is DendyConsole system)
        {
            var ram = system.ExecutableRam;
            if (!ram.IsEmpty)
            {
                return ram[(address - 0x6000)..];
            }
        }
        return InternalRamFrom(address);
    }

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
