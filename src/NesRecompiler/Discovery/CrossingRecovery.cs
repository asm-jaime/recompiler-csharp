namespace NesRecompiler.Discovery;

internal sealed record CrossingCheck(TraceSite Previous, TraceSite FirstCompare, TraceSite SkipBelow,
    TraceSite Current, TraceSite SecondCompare, TraceSite SkipAbove)
{
    public TraceSite[] Body => [Previous, FirstCompare, SkipBelow, Current, SecondCompare, SkipAbove];
}

internal sealed class CrossingRecovery
{
    public IEnumerable<CrossingCheck> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var previous in map.Sites)
        {
            if (previous.Code.Opcode != 0xA5 ||
                previous.Next is not { Code.Opcode: 0xC9 } first ||
                first.Next is not { Code.Opcode: 0x90, Code.Operand: > 6 and < 128 } below ||
                below.Next is not { Code.Opcode: 0xA5 } current ||
                current.Code.Operand == previous.Code.Operand ||
                current.Next is not { Code.Opcode: 0xC9 } second ||
                second.Code.Operand != first.Code.Operand ||
                second.Next is not { Code.Opcode: 0xB0 } above ||
                above.TakenPc != below.TakenPc || above.TakenPc <= above.NextPc)
            {
                continue;
            }
            var check = new CrossingCheck(previous, first, below, current, second, above);
            if (check.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return check;
            }
        }
    }
}
