using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record CheckBranch(TraceSite Input, TraceSite Branch, string Role, bool Allows = false);
internal sealed record ActionCheck(string Name, TraceSite First, TraceSite? Second, CheckBranch[] Conditions);

internal sealed class ActionCheckRecovery(ExecutionMap map)
{
    public IEnumerable<ActionCheck> Find(ActionMotion motion, EntryStorage storage, ReturnedDecision decision)
    {
        if (storage.SaveX.Predecessors is not [var read] || read.Predecessors is not [var save] ||
            save.Code.Operation != LoadX || save.Code.Operand != storage.Index.Code.Operand)
        {
            yield break;
        }
        foreach (var step in motion.Steps)
        {
            var action = decision.Effects.Single(effect => effect.Name == step.Name);
            var candidates = new ReturnedRecovery().Reachable(action.Destination)
                .Where(site => site.Code is { Operation: LoadX or LoadY, Mode: AddressMode.ZeroPage } &&
                    site.Code.Operand == step.Change.Code.Operand)
                .Select(site => Match(site, action, step, save)).OfType<ActionCheck>().ToArray();
            if (candidates is [var check])
            {
                yield return check;
            }
        }
    }

    private ActionCheck? Match(TraceSite load, ChoiceEffect action, OffsetStep step, TraceSite save)
    {
        var register = load.Code.Operation switch { LoadX => CompareX, _ => CompareY };
        var change = action.Update.Code.Operation switch { Increment => IncrementY, _ => DecrementY };
        if (load.Next is not { Code.Mode: AddressMode.Immediate } limit || limit.Code.Operation != register ||
            limit.Next is not { Code.Operation: BranchIfCarryClear or BranchIfCarrySet } skip ||
            skip.At(skip.TakenPc) is not { Code.Operation: JumpToSubroutine } align ||
            !new ActionAlignmentRecovery(map).LeadsTo(align, step.Change) ||
            skip.Next is not { Code: { Operation: LoadY, Mode: AddressMode.ZeroPage } } cell ||
            cell.Code.Operand != action.Update.Code.Operand)
        {
            return null;
        }
        var edge = cell;
        if (cell.Next is { Code: { Operation: CompareY, Mode: AddressMode.Immediate } } compare)
        {
            edge = compare;
        }
        if (edge.Next is not { Code.Operation: BranchIfEqual or BranchIfCarrySet } boundary ||
            edge == cell && boundary.Code.Operation != BranchIfEqual ||
            map.FixedInstruction(boundary.TakenPc) is not { Operation: JumpAbsolute } reject ||
            reject.Operand != save.Pc || reject.NextAddress != align.Pc ||
            boundary.Next is not { } neighbor || neighbor.Code.Operation != change ||
            neighbor.Next is not { Code: { Operation: LoadAccumulator, Mode: AddressMode.IndirectIndexed } } first)
        {
            return null;
        }

        var conditions = new List<CheckBranch> { new(limit, skip, "Skip", true), new(edge, boundary, "Boundary") };
        TraceSite? second = null;
        var input = first.Next;
        while (input is { Code: { Operation: CompareAccumulator, Mode: AddressMode.Immediate } } &&
            input.Next is { } branch && conditions.Count < 16)
        {
            var role = second switch { null => "First", _ => "Second" };
            if (branch.Code.Operation == BranchIfNotEqual && branch.TakenPc == align.Pc && branch.NextPc == reject.Address)
            {
                conditions.Add(new CheckBranch(input, branch, role, true));
                return new ActionCheck(step.Name, first, second, conditions.ToArray());
            }
            if (branch.Code.Operation != BranchIfEqual || branch.TakenPc != reject.Address)
            {
                break;
            }
            conditions.Add(new CheckBranch(input, branch, role));
            input = branch.Next;
            if (second == null && input is { Code: { Operation: LoadAccumulator, Mode: AddressMode.IndirectIndexed } })
            {
                second = input;
                input = second.Next;
            }
        }
        return null;
    }
}
