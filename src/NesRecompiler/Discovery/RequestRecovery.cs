using NesRecompiler.Decoding;

namespace NesRecompiler.Discovery;

internal sealed record RequestBypass(TraceSite Current, TraceSite Compare, TraceSite Skip, TraceSite? Reload);

internal sealed record RequestCheck(TraceSite Input, TraceSite Mask, TraceSite Inactive, TraceSite Position,
    TraceSite Boundary, TraceSite Blocked, TraceSite Value, TraceSite Commit, RequestBypass? Bypass)
{
    public IEnumerable<TraceSite> Body
    {
        get
        {
            yield return Input;
            yield return Mask;
            yield return Inactive;
            if (Bypass is { } bypass)
            {
                yield return bypass.Current;
                yield return bypass.Compare;
                yield return bypass.Skip;
            }
            yield return Position;
            yield return Boundary;
            yield return Blocked;
            if (Bypass?.Reload is { } reload)
            {
                yield return reload;
            }
            yield return Value;
            yield return Commit;
        }
    }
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
                mask.Next is not { Code.Opcode: 0xF0 } inactive ||
                Match(input, mask, inactive) is not { } check)
            {
                continue;
            }
            var fields = check.Body.Where(site => site.Code.Mode == AddressMode.ZeroPage && site != check.Bypass?.Reload)
                .Select(site => site.Code.Operand).ToArray();
            if (fields.Distinct().Count() == fields.Length &&
                check.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1))
            {
                yield return check;
            }
        }
    }

    private RequestCheck? Match(TraceSite input, TraceSite mask, TraceSite inactive)
    {
        var position = inactive.Next;
        RequestBypass? bypass = null;
        if (inactive.Code.Operand is 16 or 18)
        {
            if (position is not { Code.Opcode: 0xA5 } current ||
                current.Next is not { Code.Opcode: 0xC9 } compare ||
                compare.Next is not { Code.Opcode: 0xF0, Code.Operand: 6 } skip)
            {
                return null;
            }
            bypass = new RequestBypass(current, compare, skip, null);
            position = skip.Next;
        }
        if (position is not { Code.Opcode: 0xA5 } ||
            position.Next is not { Code.Opcode: 0xC5 or 0xC9 } boundary ||
            boundary.Next is not { Code.Opcode: 0xF0 } blocked ||
            blocked.Next is not { } accepted)
        {
            return null;
        }
        var value = accepted;
        if (bypass != null)
        {
            if (boundary.Code.Opcode != 0xC9 || bypass.Skip.At(bypass.Skip.TakenPc) != accepted)
            {
                return null;
            }
            if (accepted.Code.Opcode == 0xA5)
            {
                if (accepted.Code.Operand != bypass.Current.Code.Operand)
                {
                    return null;
                }
                bypass = bypass with { Reload = accepted };
                value = accepted.Next;
            }
        }
        if (value is not { Code.Opcode: 0xA9 } ||
            value.Next is not { Code.Opcode: 0x85 } commit ||
            inactive.TakenPc != commit.NextPc || blocked.TakenPc != commit.NextPc)
        {
            return null;
        }
        return new RequestCheck(input, mask, inactive, position, boundary, blocked, value, commit, bypass);
    }
}
