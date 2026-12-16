using NesRecompiler.Decoding;
using Recompiler.Core;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record CellAxis(TraceSite Cell, TraceSite Offset, TraceSite Screen, int Size);
internal sealed record CellStep(Direction Direction, TraceSite Call, Instruction Gate, Instruction Veto,
    Instruction Align, Instruction Carry, int Center);
internal sealed record CellActor(CellAxis X, CellAxis Y, TraceSite CopyX, TraceSite CopyY, CellStep[] Steps);

internal sealed class CellActorRecovery(ExecutionMap map)
{
    public IEnumerable<CellActor> Find()
    {
        if (map.Cartridge.HasBankedProgram)
        {
            yield break;
        }
        var axes = map.Sites.Select(Axis).OfType<CellAxis>().ToArray();
        foreach (var x in axes)
        {
            if (x.Screen.Next is not { } next || axes.SingleOrDefault(axis => axis.Cell == next) is not { } y ||
                x.Size != y.Size || new[] { x.Cell, x.Offset, y.Cell, y.Offset, x.Screen, y.Screen }
                    .Select(site => site.Code.Operand).Distinct().Count() != 6 ||
                Copies(x, y).Take(2).ToArray() is not [var copy])
            {
                continue;
            }
            var steps = map.Sites.Select(site => Step(site, x, y)).OfType<CellStep>().ToArray();
            if (steps.Length == 4 && steps.Select(step => step.Direction).Distinct().Count() == 4 &&
                steps.Select(step => step.Gate.Operand).Distinct().Count() == 1 &&
                steps.Select(step => step.Center).Distinct().Count() == 1)
            {
                yield return new CellActor(x, y, copy.X, copy.Y, steps);
            }
        }
    }

    private CellAxis? Axis(TraceSite cell)
    {
        if (cell.Code is not { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage })
        {
            return null;
        }
        var site = cell.Next;
        var size = 1;
        while (site is { Code: { Operation: ShiftLeft, Mode: AddressMode.Accumulator } } && size < 128)
        {
            size *= 2;
            site = site.Next;
        }
        if (size < 2 || site?.Code.Operation != ClearCarry ||
            site.Next is not { Code: { Operation: AddWithCarry, Mode: AddressMode.ZeroPage } } offset)
        {
            return null;
        }
        site = offset.Next;
        for (var count = 0; count < 4 && site?.Code.Operation is SetCarry or SubtractWithCarry or AddWithCarry; count++)
        {
            site = site.Next;
        }
        if (site?.Code.Operation == StoreAccumulatorZeroPage)
        {
            return new CellAxis(cell, offset, site, size);
        }
        return null;
    }

    private IEnumerable<(TraceSite X, TraceSite Y)> Copies(CellAxis x, CellAxis y)
    {
        foreach (var load in map.Sites.Where(site => site.Code is { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage }
            && site.Code.Operand == y.Screen.Code.Operand))
        {
            if (load.Next is not { Code: { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } } store ||
                store.Code.Operand % 256 != 0 || !map.Fields.TryGetValue(store.Code.Operand, out var buffer) || !buffer.SpriteBuffer)
            {
                continue;
            }
            foreach (var read in store.Block().Take(16))
            {
                if (read.Code is { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } &&
                    read.Code.Operand == x.Screen.Code.Operand &&
                    read.Next is { Code: { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } } write &&
                    write.Code.Operand == store.Code.Operand + 3)
                {
                    yield return (write, store);
                }
            }
        }
    }

    private CellStep? Step(TraceSite call, CellAxis x, CellAxis y)
    {
        if (call.Code.Operation != JumpToSubroutine || call.Continuations.Count != 1 ||
            call.Predecessors is not [{ Code.Operation: BranchIfEqual } skip] || skip.TakenPc != call.NextPc ||
            skip.Predecessors is not [{ Code: { Operation: And, Mode: AddressMode.Immediate } } mask] ||
            !System.Numerics.BitOperations.IsPow2((uint)mask.Code.Operand) ||
            Sequence(call.Code.Operand, 5) is not
                [{ Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } load,
                 { Operation: CompareAccumulator, Mode: AddressMode.Immediate } compare,
                 var branch, { Mode: AddressMode.ZeroPage } direct, { Operation: JumpAbsolute } exit] ||
            direct.Operand != load.Operand || Taken(branch) != exit.NextAddress)
        {
            return null;
        }
        var horizontal = load.Operand == x.Offset.Code.Operand;
        var axis = horizontal switch { true => x, false => y };
        var other = horizontal switch { true => y, false => x };
        if (load.Operand != axis.Offset.Code.Operand)
        {
            return null;
        }
        var direction = (horizontal, branch.Operation, direct.Operation) switch
        {
            (true, BranchIfCarrySet, Increment) => Direction.Right,
            (false, BranchIfCarrySet, Increment) => Direction.Down,
            (true, BranchIfCarryClear, Decrement) => Direction.Left,
            (false, BranchIfCarryClear, Decrement) => Direction.Up,
            _ => Direction.Unknown
        };
        var center = compare.Operand - (direct.Operation switch { Decrement => 1, _ => 0 });
        if (direction == Direction.Unknown || center <= 0 || center >= axis.Size)
        {
            return null;
        }
        var site = map.FixedInstruction(exit.NextAddress);
        for (var count = 0; count < 16 && site?.Operation is LoadY or IncrementY or DecrementY or
            LoadAccumulator or StoreAccumulatorZeroPage; count++)
        {
            site = map.FixedInstruction(site.NextAddress);
        }
        if (site is not { Operation: JumpToSubroutine } gate ||
            map.FixedInstruction(gate.NextAddress) is not { Operation: BranchIfNotEqual } veto ||
            Taken(veto) != exit.Operand ||
            map.FixedInstruction(veto.NextAddress) is not { Operation: JumpToSubroutine } align ||
            !Aligns(align, other.Offset.Code.Operand, center) ||
            map.FixedInstruction(align.NextAddress) is not { } change ||
            change.Operation != direct.Operation || change.Mode != direct.Mode || change.Operand != direct.Operand ||
            Carry(change, axis, exit.Operand) is not { } carry)
        {
            return null;
        }
        return new CellStep(direction, call, gate, veto, align, carry, center);
    }

    private Instruction? Carry(Instruction change, CellAxis axis, ushort end)
    {
        var site = change.NextAddress;
        var last = axis.Size - 1;
        if (change.Operation == Increment)
        {
            if (Sequence(site, 3) is not [{ Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } offset,
                { Operation: CompareAccumulator, Mode: AddressMode.Immediate } size, { Operation: BranchIfNotEqual } full] ||
                offset.Operand != change.Operand || size.Operand != axis.Size || Taken(full) != end)
            {
                return null;
            }
            site = full.NextAddress;
            last = 0;
        }
        else if (map.FixedInstruction(site) is { Operation: BranchIfPositive } positive && Taken(positive) == end)
        {
            site = positive.NextAddress;
        }
        else
        {
            return null;
        }
        if (Sequence(site, 3) is [{ Operation: LoadAccumulatorImmediate } reset,
            { Operation: StoreAccumulatorZeroPage } save, { Mode: AddressMode.ZeroPage } carry] &&
            reset.Operand == last && save.Operand == change.Operand && carry.Operation == change.Operation &&
            carry.Operand == axis.Cell.Code.Operand && carry.NextAddress == end)
        {
            return carry;
        }
        return null;
    }

    private bool Aligns(Instruction call, ushort offset, int center) =>
        Sequence(call.Operand, 9) is [{ Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } load,
            { Operation: CompareAccumulator, Mode: AddressMode.Immediate } compare,
            { Operation: BranchIfCarryClear } less, { Operation: BranchIfEqual } equal,
            { Operation: Decrement, Mode: AddressMode.ZeroPage } decrease, { Operation: ReturnFromSubroutine },
            { Operation: Increment, Mode: AddressMode.ZeroPage } increase, { Operation: ReturnFromSubroutine },
            { Operation: ReturnFromSubroutine } done] &&
        load.Operand == offset && compare.Operand == center && Taken(less) == increase.Address &&
        Taken(equal) == done.Address && decrease.Operand == offset && increase.Operand == offset;

    private ushort Taken(Instruction branch) => unchecked((ushort)(branch.NextAddress + (sbyte)branch.Operand));

    internal Instruction[] Sequence(ushort address, int length)
    {
        var result = new Instruction[length];
        for (var index = 0; index < length; index++)
        {
            if (map.FixedInstruction(address) is not { } instruction)
            {
                return [];
            }
            result[index] = instruction;
            address = instruction.NextAddress;
        }
        return result;
    }
}
