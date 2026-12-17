namespace NesRecompiler.Discovery;

internal sealed record ContactRoutine(TraceSite Entry, TraceSite[] Body, TraceSite[] Callers,
    ushort X, ushort Y, ushort OtherX, ushort OtherY, ushort LimitX, ushort LimitY, ushort Result, byte Hit);

internal sealed class ContactRecovery
{
    private sealed record Axis(ushort First, ushort Second, ushort Limit, TraceSite Branch, TraceSite[] Sites);

    public IEnumerable<ContactRoutine> Discover(ExecutionMap map)
    {
        var calls = new MovementRecovery();
        foreach (var entry in map.Sites)
        {
            if (entry.Code is not { Opcode: 0xA9, Operand: 0 } ||
                entry.Next is not { Code.Opcode: 0x8D } clear ||
                ReadAxis(clear.Next, 32) is not { } horizontal ||
                ReadAxis(horizontal.Branch.Next, 5) is not { } vertical ||
                vertical.Branch.Next is not { Code.Opcode: 0xA9, Code.Operand: > 0 } hit ||
                hit.Next is not { Code.Opcode: 0x8D } store || store.Code.Operand != clear.Code.Operand ||
                store.Next is not { Code.Opcode: 0x60 } exit ||
                horizontal.Branch.At(horizontal.Branch.TakenPc) != exit ||
                vertical.Branch.At(vertical.Branch.TakenPc) != exit || entry.Pc / 8192 != exit.Pc / 8192)
            {
                continue;
            }
            var callers = calls.Callers(entry);
            ushort[] fields = [horizontal.First, horizontal.Second, horizontal.Limit,
                vertical.First, vertical.Second, vertical.Limit, clear.Code.Operand];
            if (callers.Length == 0 || fields.Distinct().Count() != fields.Length ||
                fields.Any(field => field is >= 2048 or (>= 256 and < 512)))
            {
                continue;
            }
            TraceSite[] body = [entry, clear, .. horizontal.Sites, .. vertical.Sites, hit, store, exit];
            if (body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return new ContactRoutine(entry, body, callers, horizontal.First, vertical.First,
                    horizontal.Second, vertical.Second, horizontal.Limit, vertical.Limit,
                    clear.Code.Operand, (byte)hit.Code.Operand);
            }
        }
    }

    private Axis? ReadAxis(TraceSite? first, byte skip)
    {
        if (first is not { Code.Opcode: 0xAD } ||
            first.Next is not { Code.Opcode: 0xCD } second ||
            second.Next is not { Code.Opcode: 0x90, Code.Operand: 7 } reverse ||
            reverse.Next is not { Code.Opcode: 0x38 } carry ||
            carry.Next is not { Code.Opcode: 0xED } subtract || subtract.Code.Operand != second.Code.Operand ||
            subtract.Next is not { Code.Opcode: 0x4C } jump ||
            reverse.At(reverse.TakenPc) is not { Code.Opcode: 0xAD } load || load.Code.Operand != second.Code.Operand ||
            load.Next is not { Code.Opcode: 0x38 } set ||
            set.Next is not { Code.Opcode: 0xED } difference || difference.Code.Operand != first.Code.Operand ||
            difference.Next is not { Code.Opcode: 0xCD } limit || jump.At(jump.Code.Operand) != limit ||
            limit.Next is not { Code.Opcode: 0xB0 } branch || branch.Code.Operand != skip)
        {
            return null;
        }
        return new Axis(first.Code.Operand, second.Code.Operand, limit.Code.Operand, branch,
            [first, second, reverse, carry, subtract, jump, load, set, difference, limit, branch]);
    }
}
