namespace NesRecompiler.Discovery;

internal sealed record SpendUpdate(TraceSite Value, TraceSite Save, TraceSite Carry, TraceSite Cost,
    TraceSite Branch, TraceSite Store)
{
    public IEnumerable<TraceSite> Body
    {
        get
        {
            yield return Value;
            yield return Save;
            yield return Carry;
            yield return Cost;
            yield return Branch;
            if (Branch.Next is { } floor)
            {
                yield return floor;
            }
            yield return Store;
        }
    }
}

internal sealed class SpendRecovery
{
    public IEnumerable<SpendUpdate> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var value in map.Sites)
        {
            if (value.Code.Opcode != 0xA5 ||
                value.Next is not { Code.Opcode: 0x85 } save ||
                save.Next is not { Code.Opcode: 0x38 } carry ||
                carry.Next is not { Code.Opcode: 0xE5 } cost ||
                cost.Next is not { Code.Opcode: 0xB0, Code.Operand: 2 } branch ||
                map.FixedInstruction(branch.NextPc) is not { Opcode: 0xA9, Operand: 0 } ||
                save.Code.Operand == cost.Code.Operand || save.Code.Operand == value.Code.Operand)
            {
                continue;
            }
            var store = branch.At(branch.TakenPc) ?? branch.Next?.Next;
            if (store is not { Code.Opcode: 0x85 } || store.Pc != branch.TakenPc ||
                store.Code.Operand != value.Code.Operand)
            {
                continue;
            }
            var update = new SpendUpdate(value, save, carry, cost, branch, store);
            if (update.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return update;
            }
        }
    }
}
