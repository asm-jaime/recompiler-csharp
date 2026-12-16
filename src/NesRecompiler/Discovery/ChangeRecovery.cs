namespace NesRecompiler.Discovery;

internal sealed record ChangeCheck(TraceSite Request, TraceSite Current, TraceSite Skip,
    TraceSite Call, TraceSite Reload, TraceSite Commit);

internal sealed class ChangeRecovery
{
    public IEnumerable<ChangeCheck> Discover(ExecutionMap map)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        foreach (var request in map.Sites)
        {
            if (request.Code.Opcode != 0xA5 ||
                request.Next is not { Code.Opcode: 0xC5, Predecessors.Count: 1 } current ||
                current.Code.Operand == request.Code.Operand ||
                current.Next is not { Code.Opcode: 0xF0, Code.Operand: >= 7 and < 128, Predecessors.Count: 1 } skip ||
                skip.At(skip.TakenPc) == null ||
                skip.Next is not { Code.Opcode: 0x20, Continuations.Count: 1 } call ||
                call.Continuations.Single() is not { Code.Opcode: 0xA5 } reload ||
                reload.Code.Operand != request.Code.Operand ||
                reload.Next is not { Code.Opcode: 0x85 } commit ||
                commit.Code.Operand != current.Code.Operand || skip.TakenPc < commit.NextPc)
            {
                continue;
            }
            TraceSite[] sites = [request, current, skip, call, reload, commit];
            if (sites.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return new ChangeCheck(request, current, skip, call, reload, commit);
            }
        }
    }
}
