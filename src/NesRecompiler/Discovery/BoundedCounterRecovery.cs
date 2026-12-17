namespace NesRecompiler.Discovery;

internal sealed record BoundedCounterUpdate(TraceSite Count, TraceSite Limit, TraceSite Branch,
    TraceSite Carry, TraceSite Increment, TraceSite Store, TraceSite Exit)
{
    public TraceSite[] Body => [Count, Limit, Branch, Carry, Increment, Store];
}

internal sealed class BoundedCounterRecovery
{
    public IEnumerable<BoundedCounterUpdate> Discover(ExecutionMap map)
    {
        foreach (var count in map.Sites)
        {
            if (count.Code is not { Opcode: 0xAD, Operand: < 2048 and not (>= 256 and < 512) } ||
                count.Next is not { Code.Opcode: 0xC9 } limit ||
                limit.Next is not { Code.Opcode: 0xB0, Code.Operand: 6 } branch ||
                branch.Next is not { Code.Opcode: 0x18 } carry ||
                carry.Next is not { Code.Opcode: 0x69, Code.Operand: 1 } increment ||
                increment.Next is not { Code.Opcode: 0x8D } store || store.Code.Operand != count.Code.Operand ||
                store.Next is not { } exit || exit.Pc != branch.TakenPc || count.Pc / 8192 != exit.Pc / 8192 ||
                branch.Successors.Any(site => site != carry && site != exit))
            {
                continue;
            }
            var update = new BoundedCounterUpdate(count, limit, branch, carry, increment, store, exit);
            if (exit.Code.ProgramOffset == count.Code.ProgramOffset + exit.Pc - count.Pc &&
                update.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                    site.Code.ProgramOffset == count.Code.ProgramOffset + site.Pc - count.Pc &&
                    (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                    (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return update;
            }
        }
    }
}
