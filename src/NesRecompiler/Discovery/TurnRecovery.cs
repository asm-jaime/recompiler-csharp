using NesRecompiler.Decoding;
using Recompiler.Core;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record Turn(TraceSite Facing, TraceSite Request, TraceSite Reverse, TraceSite Compare,
    TraceSite Skip, TraceSite AlignX, TraceSite AlignY, TraceSite SetFacing, TraceSite Proposal,
    DirectionTable Heading, MovementModel Model, TurnAlignment Vertical);

internal sealed class TurnRecovery(ExecutionMap map)
{
    public Turn? Find(ActorStorage storage, string actor)
    {
        var directions = new DirectionRecovery();
        if (directions.Find(storage) is not { } heading || directions.Deltas(map.Cartridge, heading) is not { } steps ||
            storage.SaveY.Next == null || LastStage(storage) is not { Next: { } proposal })
        {
            return null;
        }
        var turns = map.Sites.Where(site => site.Code.Operation == LoadAccumulator &&
            site.Code.Mode == heading.Field.Code.Mode && site.Code.Operand == heading.Field.Code.Operand)
            .Select(site => Match(site, storage, heading, steps, proposal, actor))
            .OfType<Turn>().Take(2).ToArray();
        if (turns is [var turn])
        {
            return turn;
        }
        return null;
    }

    private TraceSite? LastStage(ActorStorage storage)
    {
        var x = storage.X.Scratch!;
        var y = storage.Y.Scratch!;
        if (x.Block().Contains(y))
        {
            return y;
        }
        if (y.Block().Contains(x))
        {
            return x;
        }
        return null;
    }

    private Turn? Match(TraceSite facing, ActorStorage storage, DirectionTable heading,
        Dictionary<int, Displacement> steps, TraceSite proposal, string actor)
    {
        if (facing.Next is not { Code: { Operation: And, Mode: AddressMode.Immediate } } mask ||
            mask.Code.Operand != heading.Mask ||
            mask.Next is not { Code: { Operation: CompareAccumulator, Mode: AddressMode.ZeroPage } } request ||
            request.Next is not { Code.Operation: BranchIfEqual } same ||
            same.Next is not { Code: { Operation: ExclusiveOr, Mode: AddressMode.Immediate } } reverse ||
            reverse.Next is not { Code: { Operation: CompareAccumulator, Mode: AddressMode.ZeroPage } } compare ||
            compare.Code.Operand != request.Code.Operand ||
            compare.Next is not { Code.Operation: BranchIfEqual } skip || skip.TakenPc != same.TakenPc ||
            skip.Next is not { } x || Alignment(x, storage.X, Axis.X) is not { } horizontal ||
            Alignment(horizontal.Next, storage.Y, Axis.Y) is not { } vertical ||
            vertical.Next.Pc != skip.TakenPc ||
            vertical.Next.Code is not { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } reload ||
            reload.Operand != request.Code.Operand ||
            vertical.Next.Next is not { Code: { Operation: Or, Mode: AddressMode.Immediate } } combine ||
            (combine.Code.Operand & heading.Mask) != 0 ||
            combine.Next is not { Code.Operation: StoreAccumulator } write ||
            write.Code.Operand != facing.Code.Operand || write.Code.Mode != facing.Code.Mode)
        {
            return null;
        }

        if (steps.Count != 4 || steps.Values.Select(delta => delta.Direction).Distinct().Count() != 4 ||
            steps.Any(pair => pair.Value.Direction == Direction.Unknown ||
                !steps.TryGetValue(pair.Key ^ reverse.Code.Operand, out var inverse) ||
                inverse != new Displacement(-pair.Value.X, -pair.Value.Y)))
        {
            return null;
        }
        return new Turn(facing, request, reverse, compare, skip, x, horizontal.Next, write, proposal,
            heading, new MovementModel(actor, 8, steps, horizontal.Alignment), vertical.Alignment);
    }

    private (TurnAlignment Alignment, TraceSite Next)? Alignment(TraceSite load, IndexedValue source, Axis axis)
    {
        if (load.Code.Operation != LoadAccumulator || load.Code.Mode != source.Load.Code.Mode ||
            load.Code.Operand != source.Base || load.Next is not { Code.Operation: ClearCarry } clear ||
            clear.Next is not { Code: { Operation: AddWithCarry, Mode: AddressMode.Immediate } } add ||
            add.Next is not { Code: { Operation: And, Mode: AddressMode.Immediate } } mask ||
            mask.Next is not { Code.Operation: StoreAccumulator } store || store.Code.Operand != source.Base ||
            store.Code.Mode != load.Code.Mode || store.Next is not { } next)
        {
            return null;
        }
        return (new TurnAlignment(axis, add.Code.Operand, mask.Code.Operand), next);
    }
}
