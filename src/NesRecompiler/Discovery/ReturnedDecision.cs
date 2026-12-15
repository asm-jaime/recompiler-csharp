using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record AxisComparison(TraceSite Argument, TraceSite Saved, TraceSite Compare, TraceSite Branch, string Relation);

internal sealed record ChoiceEffect(byte Result, TraceSite Destination, TraceSite Update, string Name);

internal sealed record ReturnedDecision(TraceSite Dispatch, TraceSite Call, AxisComparison X, AxisComparison Y, ChoiceEffect[] Effects);

internal sealed class ReturnedRecovery
{
    public IEnumerable<ReturnedDecision> Find(ExecutionMap map)
    {
        foreach (var dispatch in map.Sites.Where(site => site.Returns.Count > 0))
        {
            if (dispatch.Block().ToArray() is not [_, { Code.Operation: TransferAccumulatorToY },
                { Code.Operation: LoadAccumulator, Code.Mode: AddressMode.AbsoluteY } high, { Code.Operation: PushAccumulator },
                { Code.Operation: LoadAccumulator, Code.Mode: AddressMode.AbsoluteY } low, { Code.Operation: PushAccumulator },
                { Code.Operation: ReturnFromSubroutine } jump] || high.Code.Operand != low.Code.Operand + 1 ||
                dispatch.Callers.ToArray() is not [var call] || call.Predecessors is not [var y] ||
                y.Predecessors is not [var x] || !Direct(x, LoadX) || !Direct(y, LoadY) ||
                call.Successors is not [var saveX] || !Direct(saveX, StoreX) ||
                saveX.Next is not { } saveY || !Direct(saveY, StoreY))
            {
                continue;
            }
            var body = Reachable(saveX).ToArray();
            if (Comparison(body, x, saveX) is not { } horizontal || Comparison(body, y, saveY) is not { } vertical)
            {
                continue;
            }
            var choices = new List<ChoiceEffect>();
            foreach (var ((index, destination), _) in jump.Destinations.OrderBy(pair => pair.Key.Index))
            {
                if ((index & 1) != 0 || !dispatch.Returns.Any(sample => sample.Result * 2 == index))
                {
                    continue;
                }
                foreach (var effect in Reachable(destination))
                {
                    if (effect.Code.Mode != AddressMode.ZeroPage || effect.Code.Operation is not (Increment or Decrement))
                    {
                        continue;
                    }
                    var axis = effect.Code.Operand switch
                    {
                        var operand when operand == x.Code.Operand => "X",
                        var operand when operand == y.Code.Operand => "Y",
                        _ => null
                    };
                    if (axis != null)
                    {
                        var direction = effect.Code.Operation switch { Increment => "Increase", _ => "Decrease" };
                        choices.Add(new ChoiceEffect((byte)(index / 2), destination, effect, direction + axis));
                        break;
                    }
                }
            }
            if (choices.Count >= 2 && choices.DistinctBy(choice => choice.Result).Count() == choices.Count &&
                choices.DistinctBy(choice => choice.Name).Count() == choices.Count)
            {
                yield return new ReturnedDecision(dispatch, call, horizontal, vertical, choices.ToArray());
            }
        }
    }

    private bool Direct(TraceSite site, Operation operation) =>
        site.Code.Operation == operation && site.Code.Mode == AddressMode.ZeroPage;

    private AxisComparison? Comparison(TraceSite[] body, TraceSite argument, TraceSite saved)
    {
        foreach (var load in body)
        {
            if (!Direct(load, LoadY) || load.Code.Operand != saved.Code.Operand)
            {
                continue;
            }
            var compare = load.Next;
            if (compare?.Code.Operation == StoreY)
            {
                compare = compare.Next;
            }
            if (compare != null && Direct(compare, CompareY) && compare.Next is { } branch &&
                new IndexedRecovery().Relation(branch.Code.Operation) is string relation)
            {
                return new AxisComparison(argument, saved, compare, branch, relation);
            }
        }
        return null;
    }

    internal IEnumerable<TraceSite> Reachable(TraceSite start)
    {
        var pending = new Queue<TraceSite>();
        var visited = new HashSet<TraceSite>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var site) && visited.Count < 192)
        {
            if (!visited.Add(site))
            {
                continue;
            }
            yield return site;
            if (site.Code.Operation is ReturnFromSubroutine or ReturnFromInterrupt or Break or JumpIndirect)
            {
                continue;
            }
            IEnumerable<TraceSite> next = site.Code.Operation switch
            {
                JumpToSubroutine => site.Continuations,
                _ => site.Successors
            };
            foreach (var successor in next)
            {
                pending.Enqueue(successor);
            }
        }
    }
}
