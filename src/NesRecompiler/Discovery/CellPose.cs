using NesRecompiler.Decoding;
using Recompiler.Core;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record PoseRange(Direction Direction, Instruction First, Instruction Last, Instruction Jump,
    Instruction? Variant, Instruction? VariantStore);
internal sealed record CellPose(TraceSite Frame, PoseRange Left, PoseRange Right, PoseRange Up, PoseRange Down);

internal sealed class CellPoseRecovery(ExecutionMap map)
{
    public CellPose? Find(CellActor actor)
    {
        var ranges = actor.Steps.Select(Range).OfType<PoseRange>().ToDictionary(range => range.Direction);
        if (ranges.Count != 4 || ranges.Values.Select(range => range.Jump.Operand).Distinct().Count() != 1 ||
            ranges.Values.Any(range => range.First.Operand > range.Last.Operand))
        {
            return null;
        }
        var left = ranges[Direction.Left];
        var right = ranges[Direction.Right];
        var up = ranges[Direction.Up];
        var down = ranges[Direction.Down];
        if (left.Variant == null || right.Variant == null || left.Variant.Operand == right.Variant.Operand ||
            left.VariantStore?.Operand != right.VariantStore?.Operand ||
            left.First.Operand != right.First.Operand || left.Last.Operand != right.Last.Operand ||
            Overlap(left, up) || Overlap(left, down) || Overlap(up, down))
        {
            return null;
        }

        var frame = actor.Y.Screen.Next;
        if (frame?.Code.Operation == JumpAbsolute)
        {
            frame = frame.At(frame.Code.Operand);
        }
        if (frame is not { Code: { Operation: LoadX, Mode: AddressMode.ZeroPage } } ||
            frame.Next is not { Code: { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteX } } ||
            frame.Code.Operand == left.VariantStore?.Operand || !Cycles(left.Jump.Operand, frame.Code.Operand))
        {
            return null;
        }
        return new CellPose(frame, left, right, up, down);
    }

    private bool Overlap(PoseRange first, PoseRange second) =>
        first.First.Operand <= second.Last.Operand && second.First.Operand <= first.Last.Operand;

    private PoseRange? Range(CellStep step)
    {
        var start = step.Carry.NextAddress;
        Instruction? variant = null;
        Instruction? store = null;
        if (step.Direction is Direction.Left or Direction.Right)
        {
            if (map.FixedInstruction(start) is not { Operation: LoadAccumulatorImmediate } value)
            {
                return null;
            }
            var next = map.FixedInstruction(value.NextAddress);
            if (next?.Operation == JumpAbsolute)
            {
                next = map.FixedInstruction(next.Operand);
            }
            if (next?.Operation != StoreAccumulatorZeroPage)
            {
                return null;
            }
            variant = value;
            store = next;
            start = next.NextAddress;
        }
        if (new CellActorRecovery(map).Sequence(start, 3) is
            [{ Operation: LoadAccumulatorImmediate } first, { Operation: LoadY, Mode: AddressMode.Immediate } last,
                { Operation: JumpAbsolute } jump])
        {
            return new PoseRange(step.Direction, first, last, jump, variant, store);
        }
        return null;
    }

    private bool Cycles(ushort start, ushort field)
    {
        var sequence = new CellActorRecovery(map);
        if (map.FixedInstruction(start)?.Operation == PushAccumulator)
        {
            if (sequence.Sequence(start, 8) is not
                [{ Operation: PushAccumulator }, { Operation: LoadAccumulator },
                    { Operation: And, Mode: AddressMode.Immediate }, { Operation: CompareAccumulator, Mode: AddressMode.Immediate },
                    { Operation: BranchIfNotEqual } skip, { Operation: LoadAccumulator }, { Operation: PullAccumulator },
                    { Operation: Increment, Mode: AddressMode.ZeroPage } counter] || counter.Operand == field ||
                sequence.Sequence(unchecked((ushort)(skip.NextAddress + (sbyte)skip.Operand)), 2) is not
                    [{ Operation: PullAccumulator }, { Operation: ReturnFromSubroutine }])
            {
                return false;
            }
            start = counter.NextAddress;
        }
        return sequence.Sequence(start, 9) is
            [{ Operation: Increment, Mode: AddressMode.ZeroPage } advance, { Operation: CompareAccumulator, Mode: AddressMode.ZeroPage } lower,
                { Operation: BranchIfCarryClear } above, { Operation: StoreAccumulatorZeroPage } reset,
                { Operation: ReturnFromSubroutine }, { Operation: CompareY, Mode: AddressMode.ZeroPage } upper,
                { Operation: BranchIfCarryClear } wrap, { Operation: ReturnFromSubroutine },
                { Operation: StoreAccumulatorZeroPage } restart] &&
            advance.Operand == field && lower.Operand == field && reset.Operand == field &&
            upper.Operand == field && restart.Operand == field &&
            above.NextAddress + (sbyte)above.Operand == upper.Address &&
            wrap.NextAddress + (sbyte)wrap.Operand == restart.Address;
    }
}
