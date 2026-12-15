using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record IndexedDecision(TraceSite Initial, TraceSite Load, TraceSite Compare, TraceSite Branch,
    TraceSite Taken, TraceSite Other, TraceSite Store, TraceSite Update, TraceSite Copy, TraceSite Repeat, string Relation)
{
    public int Value => Load.Code.Operand;
    public int Target => Compare.Code.Operand;
    public int Step => Store.Code.Operand;
    public int Buffer => Copy.Code.Operand;
    public int Last => Initial.Code.Operand;
}

internal sealed class IndexedRecovery
{
    public IEnumerable<IndexedDecision> Find(ExecutionMap map)
    {
        foreach (var initial in map.Sites.Where(site => site.Code.Operation == LoadXImmediate))
        {
            if (initial.Code.Operand is 0 or > 63 || initial.Next is not { } load ||
                load.Code is not { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteX } ||
                load.Block().ToArray() is not [_, var compare, var branch] ||
                compare.Code is not { Operation: CompareAccumulator, Mode: AddressMode.ZeroPage or AddressMode.Absolute } ||
                Relation(branch.Code.Operation) is not string relation ||
                branch.At(branch.TakenPc) is not { Code.Operation: LoadAccumulatorImmediate } taken ||
                branch.Next is not { Code.Operation: LoadAccumulatorImmediate } other ||
                Join(taken) is not { } store || Join(other) != store ||
                store.Code is not { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteX })
            {
                continue;
            }
            if (store.Block().ToArray() is not [_, { Code.Operation: ClearCarry }, var reload, var add, var update,
                { Code.Operation: TransferXToAccumulator }, { Code.Operation: ShiftLeft, Code.Mode: AddressMode.Accumulator },
                { Code.Operation: ShiftLeft, Code.Mode: AddressMode.Accumulator }, { Code.Operation: TransferAccumulatorToY },
                var source, var copy, { Code.Operation: DecrementX }, { Code.Operation: BranchIfPositive } repeat] ||
                repeat.At(repeat.TakenPc) != load || repeat.Next == null ||
                !Matches(reload, LoadAccumulator, load) || !Matches(add, AddWithCarry, store) ||
                !Matches(update, StoreAccumulator, load) || !Matches(source, LoadAccumulator, load) ||
                copy.Code is not { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY })
            {
                continue;
            }
            var decision = new IndexedDecision(initial, load, compare, branch, taken, other, store, update, copy, repeat, relation);
            if (decision.Value != decision.Target && decision.Buffer + decision.Last * 4 < 2048 && decision.Target < 2048 &&
                decision.Value + decision.Last < 2048 && decision.Step + decision.Last < 2048)
            {
                yield return decision;
            }
        }
    }

    private TraceSite? Join(TraceSite definition)
    {
        var exit = definition.Next;
        return exit?.Code.Operation switch
        {
            JumpAbsolute => exit.At(exit.Code.Operand),
            BranchIfNotEqual when definition.Code.Operand != 0 => exit.At(exit.TakenPc),
            BranchIfEqual when definition.Code.Operand == 0 => exit.At(exit.TakenPc),
            _ => exit
        };
    }

    private bool Matches(TraceSite site, Operation operation, TraceSite field) =>
        site.Code.Operation == operation && site.Code.Mode == field.Code.Mode && site.Code.Operand == field.Code.Operand;

    public string? Relation(Operation operation) => operation switch
    {
        BranchIfCarryClear => "<",
        BranchIfCarrySet => ">=",
        BranchIfEqual => "==",
        BranchIfNotEqual => "!=",
        _ => null
    };
}
