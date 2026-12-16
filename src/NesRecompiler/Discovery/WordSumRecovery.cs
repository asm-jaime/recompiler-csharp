namespace NesRecompiler.Discovery;

internal sealed record WordSumUpdate(TraceSite Value, TraceSite Carry, TraceSite Amount, TraceSite Store,
    TraceSite HighValue, TraceSite HighAmount, TraceSite HighStore)
{
    public TraceSite[] Body => [Value, Carry, Amount, Store, HighValue, HighAmount, HighStore];
}

internal sealed class WordSumRecovery
{
    public IEnumerable<WordSumUpdate> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var value in map.Sites)
        {
            if (value.Code.Opcode != 0xA5 ||
                value.Next is not { Code.Opcode: 0x18 } carry ||
                carry.Next is not { Code.Opcode: 0x65 } amount ||
                amount.Next is not { Code.Opcode: 0x85 } store ||
                store.Next is not { Code.Opcode: 0xA5 } highValue ||
                highValue.Next is not { Code.Opcode: 0x65 } highAmount ||
                highAmount.Next is not { Code.Opcode: 0x85 } highStore ||
                store.Code.Operand != value.Code.Operand || highStore.Code.Operand != highValue.Code.Operand ||
                highValue.Code.Operand != value.Code.Operand + 1 || highAmount.Code.Operand != amount.Code.Operand + 1 ||
                Math.Abs(value.Code.Operand - amount.Code.Operand) < 2)
            {
                continue;
            }
            var update = new WordSumUpdate(value, carry, amount, store, highValue, highAmount, highStore);
            if (update.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return update;
            }
        }
    }
}
