namespace NesRecompiler.Discovery;

internal sealed record RequestCheck(TraceSite Input, TraceSite Mask, TraceSite Inactive, TraceSite Position,
    TraceSite Boundary, TraceSite Blocked, TraceSite Value, TraceSite Commit)
{
    public TraceSite[] Body => [Input, Mask, Inactive, Position, Boundary, Blocked, Value, Commit];
}

internal sealed class RequestRecovery
{
    public IEnumerable<RequestCheck> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var input in map.Sites)
        {
            if (input.Code.Opcode != 0xA5 ||
                input.Next is not { Code.Opcode: 0x29 } mask ||
                !System.Numerics.BitOperations.IsPow2((uint)mask.Code.Operand) ||
                mask.Next is not { Code.Opcode: 0xF0, Code.Operand: 10 } inactive ||
                inactive.Next is not { Code.Opcode: 0xA5 } position ||
                position.Next is not { Code.Opcode: 0xC5 or 0xC9 } boundary ||
                boundary.Next is not { Code.Opcode: 0xF0, Code.Operand: 4 } blocked ||
                blocked.Next is not { Code.Opcode: 0xA9 } value ||
                value.Next is not { Code.Opcode: 0x85 } commit ||
                inactive.TakenPc != commit.NextPc || blocked.TakenPc != commit.NextPc)
            {
                continue;
            }
            var check = new RequestCheck(input, mask, inactive, position, boundary, blocked, value, commit);
            var fields = check.Body.Where(site => site.Code.Mode == Decoding.AddressMode.ZeroPage)
                .Select(site => site.Code.Operand).ToArray();
            if (fields.Distinct().Count() == fields.Length &&
                check.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return check;
            }
        }
    }
}
