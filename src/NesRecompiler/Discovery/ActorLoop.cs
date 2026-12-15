using NesRecompiler.Decoding;
using Recompiler.Core;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record ActorLoop(TraceSite Active, TraceSite Request, DirectionTable Heading,
    TraceSite Align, TraceSite Bias, TraceSite Mask, TraceSite Gate, TraceSite Finish,
    TraceSite Draw, TraceSite Drawn, int Buffer, MovementModel Model);

internal sealed class ActorLoopRecovery(ExecutionMap map)
{
    public ActorLoop? Find(ActorStorage storage, string name)
    {
        if (map.Cartridge.UsesMmc3 || new DirectionRecovery().Find(storage) is not { } heading ||
            heading.Mask > 15 || storage.Selector.ActiveCalls.ToArray() is not [var call] ||
            call.Successors is not [var request] || !Indexed(request, LoadAccumulator) ||
            call.Predecessors is not [var save] || save.Code is not { Operation: StoreX, Mode: AddressMode.ZeroPage } ||
            save.Code.Operand != storage.Selector.Code.Operand ||
            save.Predecessors is not [{ Code.Operation: BranchIfEqual } skip] || skip.Next != save ||
            skip.Predecessors is not [var active] || !Indexed(active, LoadAccumulator))
        {
            return null;
        }

        if (request.Next is not { Code.Operation: BranchIfEqual } idle ||
            idle.Next is not { } compare || !Indexed(compare, CompareAccumulator, heading.Field.Code.Operand) ||
            compare.Next is not { Code.Operation: BranchIfEqual } same || same.TakenPc != heading.Field.Pc ||
            same.Next is not { } turn || !Indexed(turn, StoreAccumulator, heading.Field.Code.Operand) ||
            turn.Next is not { } align || !Indexed(align, LoadAccumulator) ||
            align.Code.Operand != storage.X.Base && align.Code.Operand != storage.Y.Base ||
            align.Next is not { Code.Operation: ClearCarry } carry ||
            carry.Next is not { Code: { Operation: AddWithCarry, Mode: AddressMode.Immediate } } bias ||
            bias.Next is not { Code: { Operation: And, Mode: AddressMode.Immediate } } mask ||
            mask.Next is not { } write || !Indexed(write, StoreAccumulator, align.Code.Operand) ||
            write.Next != heading.Field)
        {
            return null;
        }

        if (storage.SaveY.Next is not { Code.Operation: ReturnFromSubroutine } finish ||
            idle.TakenPc != finish.Pc || storage.Y.Scratch!.Next is not { } gate || !Indexed(gate, LoadAccumulator) ||
            gate.Next is not { Code.Operation: BranchIfNotEqual } veto || veto.TakenPc != finish.Pc ||
            veto.Next != storage.Selector || call.Continuations.ToArray() is not [var draw] ||
            draw.Code is not { Operation: LoadY, Mode: AddressMode.AbsoluteX } ||
            draw.Next is not { } x || !Indexed(x, LoadAccumulator, storage.X.Base) ||
            x.Next is not { Code: { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } } copyX ||
            copyX.Next is not { } y || !Indexed(y, LoadAccumulator, storage.Y.Base) ||
            y.Next is not { Code: { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } } copyY ||
            copyX.Code.Operand != copyY.Code.Operand + 3 || copyY.Code.Operand % 256 != 0 ||
            copyY.Code.Operand >= 2048 || copyY.Next is not { } drawn || drawn.Pc != skip.TakenPc ||
            !storage.Drawings.Any(item => item.X.Load == x && item.Y.Load == y))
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
            int Delta(TraceSite table) => (sbyte)map.Cartridge.Read((ushort)(table.Code.Operand + index));
            if (heading.Horizontal.Code.Operand + index > ushort.MaxValue ||
                heading.Vertical.Code.Operand + index > ushort.MaxValue)
            {
                return null;
            }
            steps.Add(index, new Displacement(Delta(heading.Horizontal), Delta(heading.Vertical)));
        }
        var axis = (align.Code.Operand == storage.X.Base) switch
        {
            true => Axis.X,
            false => Axis.Y
        };
        var alignment = new TurnAlignment(axis, bias.Code.Operand, mask.Code.Operand);
        return new ActorLoop(active, request, heading, align, bias, mask, gate, finish, draw, drawn,
            copyY.Code.Operand, new MovementModel(name, 8, steps, alignment));
    }

    private bool Indexed(TraceSite site, Operation operation, int? field = null) =>
        site.Code.Operation == operation && site.Code.Mode is AddressMode.AbsoluteX or AddressMode.ZeroPageX &&
        site.Code.Operand < 2048 && (field == null || site.Code.Operand == field);
}
