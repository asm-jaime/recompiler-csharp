using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record RangeCheck(TraceSite Read, TraceSite High, TraceSite Zero, TraceSite Compare, TraceSite Low);

internal sealed class StepCheckRecovery
{
    public (RangeCheck First, RangeCheck Second)? Find(ActorStorage storage)
    {
        var attempts = storage.Movements.Where(step => step.Outcome != "Unknown").ToArray();
        var reads = attempts.SelectMany(step => step.Tests).Select(test => test.Load).Distinct().ToArray();
        if (reads.Length != 2 || attempts.Any(step => step.Tests.Count == 0) ||
            attempts.Select(step => step.Tests[0].Load).Distinct().ToArray() is not [var start] ||
            Check(start) is not { } first || Check(reads.Single(read => read != start)) is not { } second ||
            first.High.TakenPc != second.High.TakenPc || second.Low.NextPc != storage.Selector.Pc ||
            !Reaches(first.Zero.At(first.Zero.TakenPc), second.Read))
        {
            return null;
        }
        foreach (var attempt in attempts)
        {
            var values = attempt.Tests.DistinctBy(test => test.Load).Select(test => test.Value).ToArray();
            var stopped = Blocks(first, values[0]);
            if (stopped != (values.Length == 1) || (stopped || Blocks(second, values[1])) != (attempt.Outcome == "SkippedPair"))
            {
                return null;
            }
        }
        return (first, second);
    }

    private bool Reaches(TraceSite? current, TraceSite target)
    {
        for (var count = 0; count < 64 && current != null; count++)
        {
            if (current == target)
            {
                return true;
            }
            if (current.Code.Operation == JumpToSubroutine && current.Continuations.ToArray() is [var continuation])
            {
                current = continuation;
                continue;
            }
            if (current.Code.Mode == AddressMode.Relative || current.Code.Operation is JumpIndirect or JumpAbsolute
                or ReturnFromInterrupt or ReturnFromSubroutine or Break)
            {
                return false;
            }
            current = current.Next;
        }
        return false;
    }

    private bool Blocks(RangeCheck check, byte value) =>
        value >= 128 || value != 0 && value < check.Compare.Code.Operand;

    private RangeCheck? Check(TraceSite read)
    {
        if (read.Next is not { Code.Operation: BranchIfNegative } high ||
            high.Next is not { Code.Operation: BranchIfEqual } zero ||
            zero.Next is not { Code: { Operation: CompareAccumulator, Mode: AddressMode.Immediate } } compare ||
            compare.Next is not { Code.Operation: BranchIfCarryClear } low ||
            high.TakenPc != low.TakenPc || zero.TakenPc != low.NextPc || high.TakenPc == low.NextPc)
        {
            return null;
        }
        return new RangeCheck(read, high, zero, compare, low);
    }
}
