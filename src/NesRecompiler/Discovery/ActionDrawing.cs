using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record SpriteStores(TraceSite Y, TraceSite X, TraceSite Complete);
internal sealed record ActionDrawing(TraceSite[] Calls, SpriteStores[] Copies);

internal sealed class ActionDrawingRecovery(ExecutionMap map)
{
    public ActionDrawing? Find(EntryStorage storage, ReturnedDecision decision)
    {
        var candidates = storage.Index.ActiveCalls.SelectMany(call => call.Continuations)
            .Where(site => site.Code.Operation == JumpToSubroutine && site.Successors.Count == 1)
            .Select(site => site.Successors.Single()).Distinct();
        var drawings = new List<ActionDrawing>();
        foreach (var start in candidates)
        {
            var body = Reachable(start);
            if (!Scaled(body, decision.X.Argument.Code.Operand) || !Scaled(body, decision.Y.Argument.Code.Operand) ||
                !body.Any(site => site.Code is { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } &&
                    site.Code.Operand == storage.Index.Code.Operand))
            {
                continue;
            }
            var calls = start.Predecessors.Where(site => site.Code.Operation == JumpToSubroutine &&
                site.Code.Operand == start.Pc && site.Continuations.Count == 1).OrderBy(site => site.Pc).ToArray();
            var copies = body.Select(Copy).OfType<SpriteStores>().OrderBy(pair => pair.Y.Pc).ToArray();
            if (calls.Length > 0 && copies.Length > 0)
            {
                drawings.Add(new ActionDrawing(calls, copies));
            }
        }
        return drawings switch { [var only] => only, _ => null };
    }

    private bool Scaled(HashSet<TraceSite> body, int field) => body.Any(site =>
        site.Code is { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } && site.Code.Operand == field &&
        site.Next is { Code: { Operation: ShiftLeft, Mode: AddressMode.Accumulator } });

    private SpriteStores? Copy(TraceSite y)
    {
        if (y.Code is not { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } ||
            y.Code.Operand % 4 != 0 || y.Code.Operand >= 2048 ||
            !map.Fields.TryGetValue(y.Code.Operand, out var buffer) || !buffer.SpriteBuffer)
        {
            return null;
        }
        foreach (var site in y.Block().Skip(1).Take(12))
        {
            if (site.Code.Operation is TransferAccumulatorToY or LoadY or IncrementY or DecrementY)
            {
                break;
            }
            if (site.Code is { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteY } &&
                site.Code.Operand == y.Code.Operand + 3 && site.Next is { Predecessors.Count: 1 } complete &&
                site.Predecessors is [{ Code: { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } } read] &&
                map.Sprites.Any(link => link.Component == "X" && link.Source == read.Code.Operand &&
                    link.Buffer / 256 == y.Code.Operand / 256))
            {
                return new SpriteStores(y, site, complete);
            }
        }
        return null;
    }

    private HashSet<TraceSite> Reachable(TraceSite start)
    {
        var pending = new Queue<TraceSite>();
        var visited = new HashSet<TraceSite>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var site) && visited.Count < 192)
        {
            if (!visited.Add(site) || site.Code.Operation is ReturnFromSubroutine or ReturnFromInterrupt or Break or JumpIndirect)
            {
                continue;
            }
            if (site.Code.Operation == JumpToSubroutine)
            {
                foreach (var continuation in site.Continuations)
                {
                    pending.Enqueue(continuation);
                }
            }
            foreach (var next in site.Successors)
            {
                if (next.Pc == site.NextPc ||
                    site.Code.Operation is JumpAbsolute or JumpToSubroutine && next.Pc == site.Code.Operand ||
                    site.Code.Mode == AddressMode.Relative && next.Pc == site.TakenPc)
                {
                    pending.Enqueue(next);
                }
            }
        }
        return visited;
    }
}
