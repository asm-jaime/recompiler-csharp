using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record ActionSchedule(TraceSite Count, TraceSite Compare, TraceSite Keep, TraceSite Restore);

internal sealed class ActionScheduleRecovery
{
    public ActionSchedule? Find(ExecutionMap map, EntryStorage storage)
    {
        var selector = storage.Index.Code.Operand;
        var matches = new List<ActionSchedule>();
        foreach (var increment in map.Sites)
        {
            if (increment.Code is not { Operation: Increment, Mode: AddressMode.ZeroPage } ||
                increment.Code.Operand != selector ||
                increment.Next is not { Code: { Operation: LoadX, Mode: AddressMode.ZeroPage } } count ||
                count.Code.Operand == selector ||
                count.Next is not { Code: { Operation: CompareX, Mode: AddressMode.ZeroPage } } compare ||
                compare.Code.Operand != selector ||
                compare.Next is not { Code.Operation: BranchIfCarrySet } keep ||
                keep.Next is not { Code: { Operation: LoadXImmediate, Operand: 1 } } first ||
                first.Next is not { Code: { Operation: StoreX, Mode: AddressMode.ZeroPage } } reset ||
                reset.Code.Operand != selector ||
                reset.Next is not { Code.Operation: JumpToSubroutine } restore ||
                keep.At(keep.TakenPc) != restore || restore.Successors is not [var entry] || entry != storage.Index)
            {
                continue;
            }
            matches.Add(new ActionSchedule(count, compare, keep, restore));
        }
        return matches switch { [var schedule] => schedule, _ => null };
    }
}
