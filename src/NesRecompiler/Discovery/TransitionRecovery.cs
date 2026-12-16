namespace NesRecompiler.Discovery;

internal sealed record TransitionLoop(TraceSite Entry, TraceSite Lookup, TraceSite Decrement, TraceSite Branch)
{
    public TraceSite[] Body => [Entry, Lookup, Decrement, Branch];
}

internal sealed class TransitionRecovery
{
    public IEnumerable<TransitionLoop> Discover(ExecutionMap map)
    {
        var cartridge = map.Cartridge;
        if (cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xAA ||
                entry.Next is not { Code.Opcode: 0xBD, Code.Operand: >= 0x8000 and <= 0xFF00 } lookup ||
                lookup.Next is not { Code.Opcode: 0xC6 } decrement ||
                decrement.Next is not { Code.Opcode: 0xD0, Code.Operand: 0xF8 } branch ||
                branch.At(branch.TakenPc) != entry || branch.Next is null)
            {
                continue;
            }
            var table = cartridge.ProgramOffset(lookup.Code.Operand);
            var loop = new TransitionLoop(entry, lookup, decrement, branch);
            if (table + 256 <= cartridge.ProgramRom.Length &&
                loop.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return loop;
            }
        }
    }
}
