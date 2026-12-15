using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record MotionField(TraceSite Scratch, TraceSite Save);
internal sealed record OffsetStep(string Name, TraceSite Change, TraceSite Branch, TraceSite Reset)
{
    public TraceSite? Compare => Change.Code.Operation switch
    {
        Increment => Change.Next!.Next,
        _ => null
    };
}
internal sealed record ActionMotion(MotionField Horizontal, MotionField? Vertical, MotionField Facing,
    TraceSite Left, TraceSite Right, TraceSite[] Saves, OffsetStep[] Steps);

internal sealed class ActionMotionRecovery
{
    public ActionMotion? Find(ReturnedDecision decision, EntryStorage storage)
    {
        var fields = ExtraFields(storage).ToArray();
        if (fields.Length < 2 || fields.DistinctBy(field => field.Scratch.Code.Operand).Count() != fields.Length ||
            fields.DistinctBy(field => field.Save.Code.Operand).Count() != fields.Length)
        {
            return null;
        }
        var steps = decision.Effects.ToDictionary(effect => effect.Name, FindStep);
        if (steps.GetValueOrDefault("DecreaseX") is not { } decrease ||
            steps.GetValueOrDefault("IncreaseX") is not { } increase ||
            decrease.Change.Code.Operand != increase.Change.Code.Operand ||
            Field(fields, decrease.Change) is not { } horizontal ||
            Heading(decrease) is not { } left || Heading(increase) is not { } right ||
            left.Code.Operand == right.Code.Operand || left.Next!.Code.Operand != right.Next!.Code.Operand ||
            Field(fields, left.Next) is not { } facing || facing == horizontal)
        {
            return null;
        }
        MotionField? vertical = null;
        foreach (var (name, step) in steps)
        {
            if (name.EndsWith('Y'))
            {
                if (step == null || Field(fields, step.Change) is not { } offset || offset == horizontal ||
                    offset == facing || vertical != null && vertical != offset)
                {
                    return null;
                }
                vertical = offset;
            }
        }
        return new ActionMotion(horizontal, vertical, facing, left, right,
            [storage.SaveX, storage.SaveY, .. fields.Select(field => field.Save)], steps.Values.OfType<OffsetStep>().ToArray());
    }

    private MotionField? Field(MotionField[] fields, TraceSite use) =>
        fields.SingleOrDefault(field => field.Scratch.Code.Operand == use.Code.Operand);

    private IEnumerable<MotionField> ExtraFields(EntryStorage storage)
    {
        var restores = storage.RestoreY.Block().Skip(2).Chunk(2).TakeWhile(pair =>
            pair is [{ Code: { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteX } },
                { Code.Operation: StoreAccumulatorZeroPage }]).ToList();
        foreach (var pair in storage.SaveY.Block().Skip(1).Chunk(2))
        {
            if (pair is not [{ Code: { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } } read,
                { Code: { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteX, Operand: <= 0x700 } } save] ||
                restores.Where(load => load[0].Code.Operand == save.Code.Operand &&
                    load[1].Code.Operand == read.Code.Operand).ToArray() is not [var restore])
            {
                yield break;
            }
            yield return new MotionField(restore[1], save);
        }
    }

    private TraceSite? Heading(OffsetStep step)
    {
        if (step.Change.Predecessors is [{ Code.Operation: StoreAccumulatorZeroPage } store] &&
            store.Predecessors is [{ Code.Operation: LoadAccumulatorImmediate } value] &&
            value.Next == store && store.Next == step.Change)
        {
            return value;
        }
        return null;
    }

    private OffsetStep? FindStep(ChoiceEffect effect)
    {
        var candidates = new List<OffsetStep>();
        var graph = new ReturnedRecovery();
        foreach (var change in graph.Reachable(effect.Destination))
        {
            if (change.Code.Mode != AddressMode.ZeroPage || change.Code.Operation != effect.Update.Code.Operation ||
                change.Pc >= effect.Update.Pc || Gate(change) is not { } branch ||
                branch.TakenPc <= effect.Update.Pc || branch.At(branch.TakenPc) == null || branch.Next == null ||
                !graph.Reachable(branch.Next).Contains(effect.Update))
            {
                continue;
            }
            var resets = graph.Reachable(effect.Update).Where(site =>
                site.Pc > effect.Update.Pc && site.Pc < branch.TakenPc &&
                site.Code.Operation == LoadAccumulatorImmediate &&
                site.Next is { Code.Operation: StoreAccumulatorZeroPage } store &&
                store.Code.Operand == change.Code.Operand).ToArray();
            if (resets is [var reset])
            {
                candidates.Add(new OffsetStep(effect.Name, change, branch, reset));
            }
        }
        return candidates switch { [var step] => step, _ => null };
    }

    private TraceSite? Gate(TraceSite change)
    {
        if (change.Code.Operation == Decrement && change.Next is { Code.Operation: BranchIfPositive } positive)
        {
            return positive;
        }
        if (change.Code.Operation == Increment &&
            change.Next is { Code: { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } } read &&
            read.Code.Operand == change.Code.Operand &&
            read.Next is { Code: { Operation: CompareAccumulator, Mode: AddressMode.Immediate } } compare &&
            compare.Next is { Code.Operation: BranchIfCarryClear } below)
        {
            return below;
        }
        return null;
    }
}
