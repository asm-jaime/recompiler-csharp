namespace NesRecompiler.Discovery;

internal sealed record ArithmeticUpdate(TraceSite Left, TraceSite Carry, TraceSite Right, TraceSite Store)
{
    public bool Subtract => Right.Code.Opcode == 0xED;
    public TraceSite[] Body => [Left, Carry, Right, Store];
}

internal sealed class ArithmeticRecovery
{
    public IEnumerable<ArithmeticUpdate> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var left in map.Sites)
        {
            if (left.Code is not { Opcode: 0xAD, Operand: < 0x2000 } ||
                left.Next is not { } carry ||
                carry.Next is not { Code.Operand: < 0x2000 } right ||
                (carry.Code.Opcode, right.Code.Opcode) is not ((0x18, 0x6D) or (0x38, 0xED)) ||
                right.Next is not { Code.Opcode: 0x8D, Code.Operand: < 0x2000 } store)
            {
                continue;
            }
            var update = new ArithmeticUpdate(left, carry, right, store);
            if (update.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return update;
            }
        }
    }
}
