using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record ActionAlignment(TraceSite X, TraceSite Y);

internal sealed class ActionAlignmentRecovery(ExecutionMap map)
{
    public ActionAlignment? Find(ActionMotion motion, ReturnedDecision decision)
    {
        if (motion.Vertical is not { } vertical)
        {
            return null;
        }
        var centers = new Dictionary<MotionField, TraceSite>();
        foreach (var step in motion.Steps)
        {
            var other = step.Name.EndsWith('X') switch
            {
                true => vertical,
                false => motion.Horizontal
            };
            var effect = decision.Effects.Single(effect => effect.Name == step.Name);
            var candidates = new ReturnedRecovery().Reachable(effect.Destination)
                .Where(site => site.Code.Operation == JumpToSubroutine && LeadsTo(site, step.Change))
                .Select(site => Center(site, other.Scratch.Code.Operand)).OfType<TraceSite>().ToArray();
            if (candidates is not [var center] || centers.TryGetValue(other, out var previous) && previous != center)
            {
                return null;
            }
            centers[other] = center;
        }
        if (centers.TryGetValue(motion.Horizontal, out var x) && centers.TryGetValue(vertical, out var y) && x != y)
        {
            return new ActionAlignment(x, y);
        }
        return null;
    }

    internal bool LeadsTo(TraceSite call, TraceSite change)
    {
        TraceSite? current = call;
        for (var index = 0; index < 8 && current != null; index++)
        {
            if (current == change)
            {
                return true;
            }
            current = current.Code.Operation switch
            {
                JumpToSubroutine when current.Continuations.Count == 1 => current.Continuations.Single(),
                JumpAbsolute => current.At(current.Code.Operand),
                LoadY or LoadAccumulatorImmediate or StoreAccumulatorZeroPage => current.Next,
                _ => null
            };
        }
        return false;
    }

    private TraceSite? Center(TraceSite call, ushort offset)
    {
        if (call.At(call.Code.Operand) is not { Code: { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } } load ||
            load.Code.Operand != offset ||
            load.Next is not { Code: { Operation: CompareAccumulator, Mode: AddressMode.Immediate } } center ||
            center.Next is not { Code.Operation: BranchIfCarryClear } less ||
            map.FixedInstruction(less.NextPc) is not { Operation: BranchIfEqual } equal ||
            map.FixedInstruction(unchecked((ushort)(equal.NextAddress + (sbyte)equal.Operand)))?.Operation != ReturnFromSubroutine ||
            map.FixedInstruction(equal.NextAddress) is not { Operation: Decrement, Mode: AddressMode.ZeroPage } decrease ||
            decrease.Operand != offset ||
            map.FixedInstruction(decrease.NextAddress) is not { Operation: JumpAbsolute } end ||
            less.TakenPc != end.NextAddress ||
            map.FixedInstruction(less.TakenPc) is not { Operation: Increment, Mode: AddressMode.ZeroPage } increase ||
            increase.Operand != offset ||
            map.FixedInstruction(increase.NextAddress) is not { Operation: JumpAbsolute } otherEnd ||
            end.Operand != otherEnd.Operand)
        {
            return null;
        }
        return center;
    }
}
