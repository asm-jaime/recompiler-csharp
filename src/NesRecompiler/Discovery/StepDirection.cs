using NesRecompiler.Runtime;
using Recompiler.Core;
using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record DirectionTable(TraceSite Field, int Mask, TraceSite Horizontal, TraceSite Vertical)
{
    public Dictionary<byte, string> Directions { get; } = [];
}

internal sealed class DirectionRecovery
{
    public DirectionTable? Find(ActorStorage storage)
    {
        if (Table(storage.X.Load) is not { } horizontal || Table(storage.Y.Load) is not { } vertical)
        {
            return null;
        }
        foreach (var field in Origins(horizontal))
        {
            if (field.Code is not { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteX or AddressMode.ZeroPageX } ||
                field.Code.Operand + storage.Indices[^1] >= 2048 ||
                field.Next is not { Code: { Operation: And, Mode: AddressMode.Immediate } mask } ||
                field.Next.Next is not { Code.Operation: TransferAccumulatorToY } transfer ||
                !Origins(vertical).Contains(transfer))
            {
                continue;
            }
            var table = new DirectionTable(field, mask.Operand, horizontal, vertical);
            foreach (var group in storage.Movements.GroupBy(step => step.DirectionIndex))
            {
                if ((group.Key & mask.Operand) == group.Key &&
                    group.Select(step => step.Direction).Distinct().ToArray() is [var direction] && direction != "Unknown")
                {
                    table.Directions.Add(group.Key, direction);
                }
            }
            if (table.Directions.Count >= 2)
            {
                return table;
            }
        }
        return null;
    }

    public Dictionary<int, Displacement>? Deltas(NromCartridge cartridge, DirectionTable heading)
    {
        if (cartridge.HasBankedProgram || heading.Mask > 15)
        {
            return null;
        }
        var steps = new Dictionary<int, Displacement>();
        for (var index = 0; index <= heading.Mask; index++)
        {
            if ((index & heading.Mask) != index)
            {
                continue;
            }
            int Delta(TraceSite table) => (sbyte)cartridge.Read((ushort)(table.Code.Operand + index));
            if (heading.Horizontal.Code.Operand + index > ushort.MaxValue ||
                heading.Vertical.Code.Operand + index > ushort.MaxValue)
            {
                return null;
            }
            steps.Add(index, new Displacement(Delta(heading.Horizontal), Delta(heading.Vertical)));
        }
        return steps;
    }

    private TraceSite? Table(TraceSite sum)
    {
        if (sum.Code.Operation == AddWithCarry && sum.Predecessors is [{ Code.Operation: ClearCarry } carry] &&
            carry.Predecessors is [{ Code: { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteY } } table] &&
            table.Code.Operand >= 0x8000)
        {
            return table;
        }
        return null;
    }

    private IEnumerable<TraceSite> Origins(TraceSite table)
    {
        var current = table;
        for (var count = 0; count < 32 && current.Predecessors is [var previous] && previous.Next == current; count++)
        {
            if (previous.Code.Operation is IncrementY or DecrementY or LoadY or JumpToSubroutine ||
                previous.Code.Mode == AddressMode.Relative)
            {
                yield break;
            }
            yield return previous;
            if (previous.Code.Operation == TransferAccumulatorToY)
            {
                if (previous.Predecessors is [var mask] && mask.Predecessors is [var field])
                {
                    yield return field;
                }
                yield break;
            }
            current = previous;
        }
    }
}
