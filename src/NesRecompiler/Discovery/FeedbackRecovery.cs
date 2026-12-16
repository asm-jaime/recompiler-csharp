using NesRecompiler.Decoding;

namespace NesRecompiler.Discovery;

internal sealed record FeedbackRoutine(TraceSite Load, TraceSite Shift, TraceSite Branch, TraceSite Feedback,
    TraceSite Store, TraceSite Return, TraceSite[] Callers)
{
    public TraceSite[] Body => [Load, Shift, Branch, Feedback, Store, Return];
}

internal sealed class FeedbackRecovery
{
    public IEnumerable<FeedbackRoutine> Discover(ExecutionMap map)
    {
        foreach (var load in map.Sites)
        {
            if (load.Code.Opcode != 0xA5 ||
                load.Next is not { Code.Opcode: 0x0A } shift ||
                shift.Next is not { Code.Opcode: 0x90, Code.Operand: 2 } branch ||
                branch.Next is not { Code.Opcode: 0x49 } feedback ||
                feedback.Next is not { Code.Opcode: 0x85 } store ||
                branch.At(branch.TakenPc) != store || store.Code.Operand != load.Code.Operand ||
                store.Next is not { Code.Opcode: 0x60 } exit)
            {
                continue;
            }
            var callers = load.Predecessors.Where(site => site.Code.Operation == Operation.JumpToSubroutine &&
                site.Code.Operand == load.Pc && site.Successors.Count == 1).ToArray();
            if (callers.Length == 0 || load.Pc / 8192 != exit.Pc / 8192)
            {
                continue;
            }
            var routine = new FeedbackRoutine(load, shift, branch, feedback, store, exit, callers);
            if (routine.Body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == load.Code.ProgramOffset + site.Pc - load.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1)))
            {
                yield return routine;
            }
        }
    }
}
