using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record ActorDispatch(TraceSite Initial, TraceSite Select, TraceSite Low, TraceSite High,
    TraceSite Jump, int Shift, int Mask, Dictionary<int, string> Actions)
{
    public int Count => Initial.Code.Operand + 1;
}

internal sealed class ActorDispatchRecovery(ExecutionMap map)
{
    public ActorDispatch? Find(ActorStorage storage, DirectionTable heading)
    {
        if (map.Cartridge.HasBankedProgram || storage.Selector.ActiveCalls.ToArray() is not [var call] ||
            InitialSlot(call, storage.Selector.Code.Operand) is not { } initial ||
            call.Successors is not [var select] || select.Code.Operation != LoadAccumulator ||
            select.Code.Mode != heading.Field.Code.Mode || select.Code.Operand != heading.Field.Code.Operand ||
            !SeparateFields(storage, select, initial.Code.Operand))
        {
            return null;
        }
        var shift = 0;
        var site = select.Next;
        while (site is { Code: { Operation: ShiftRight, Mode: AddressMode.Accumulator } } && shift < 8)
        {
            shift++;
            site = site.Next;
        }
        if (site is not { Code: { Operation: And, Mode: AddressMode.Immediate } mask } ||
            (mask.Operand & 1) != 0 || site.Next?.Code.Operation != TransferAccumulatorToY ||
            site.Next.Next is not { Code: { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteY } } low ||
            low.Next is not { Code.Operation: StoreAccumulatorZeroPage } saveLow ||
            saveLow.Next is not { Code: { Operation: LoadAccumulator, Mode: AddressMode.AbsoluteY } } high ||
            high.Next is not { Code.Operation: StoreAccumulatorZeroPage } saveHigh ||
            saveHigh.Next is not { Code.Operation: JumpIndirect } jump ||
            low.Code.Operand < 0x8000 || high.Code.Operand != low.Code.Operand + 1 ||
            saveLow.Code.Operand != jump.Code.Operand || saveHigh.Code.Operand != jump.Code.Operand + 1)
        {
            return null;
        }
        var effectiveMask = mask.Operand & (byte.MaxValue >> shift);
        if (high.Code.Operand + effectiveMask > ushort.MaxValue)
        {
            return null;
        }
        var actions = new Dictionary<int, string>();
        for (var offset = 0; offset <= effectiveMask; offset += 2)
        {
            if ((offset & effectiveMask) != offset)
            {
                continue;
            }
            var target = (ushort)(map.Cartridge.Read((ushort)(low.Code.Operand + offset)) |
                map.Cartridge.Read((ushort)(high.Code.Operand + offset)) << 8);
            if (target >= 0x8000 && map.Cartridge.Read(target) == 0x60)
            {
                actions.Add(offset, "NoUpdate");
            }
            else if (jump.At(target) is { } handler)
            {
                actions.Add(offset, ReachesHeading(handler, heading.Field) switch
                {
                    true => "Movement",
                    false => "Other"
                });
            }
        }
        if (!actions.ContainsValue("NoUpdate") || !actions.ContainsValue("Movement"))
        {
            return null;
        }
        return new ActorDispatch(initial, select, low, high, jump, shift, effectiveMask, actions);
    }

    private TraceSite? InitialSlot(TraceSite call, ushort selector)
    {
        if (call.Continuations.ToArray() is not [{ Code.Operation: Decrement } decrement] ||
            decrement.Code.Mode != AddressMode.ZeroPage || decrement.Code.Operand != selector ||
            decrement.Next is not { Code.Operation: BranchIfPositive } repeat ||
            repeat.At(repeat.TakenPc) is not { Code: { Operation: LoadX, Mode: AddressMode.ZeroPage } } load ||
            load.Code.Operand != selector || load.Predecessors.Where(site => site != repeat).ToArray() is not [var previous])
        {
            return null;
        }
        for (var depth = 0; depth < 12 && previous.Predecessors is [var before]; depth++)
        {
            if (previous.Code.Operation == StoreAccumulatorZeroPage && previous.Code.Operand == selector &&
                before.Code is { Operation: LoadAccumulatorImmediate, Operand: < 128 })
            {
                return before;
            }
            if (previous.Code.Operation is not (LoadAccumulator or LoadAccumulatorAbsolute or BranchIfEqual or BranchIfNotEqual))
            {
                break;
            }
            previous = before;
        }
        return null;
    }

    private bool SeparateFields(ActorStorage storage, TraceSite select, int last)
    {
        var fields = new[] { storage.X.Load, storage.Y.Load, select }.OrderBy(site => site.Code.Operand).ToArray();
        return last >= storage.Indices[^1] &&
            fields.All(site => site.Code.Operand + last < (site.Code.Mode switch
            {
                AddressMode.ZeroPageX => 256,
                _ => 2048
            })) &&
            fields[0].Code.Operand + last < fields[1].Code.Operand &&
            fields[1].Code.Operand + last < fields[2].Code.Operand;
    }

    private bool ReachesHeading(TraceSite handler, TraceSite heading)
    {
        var pending = new Queue<TraceSite>();
        var visited = new HashSet<TraceSite>();
        pending.Enqueue(handler);
        while (pending.TryDequeue(out var site) && visited.Count < 64)
        {
            if (site == heading)
            {
                return true;
            }
            if (!visited.Add(site) || site.Code.Operation is ReturnFromSubroutine or ReturnFromInterrupt or JumpIndirect)
            {
                continue;
            }
            IEnumerable<TraceSite> successors = site.Successors;
            if (site.Code.Operation == JumpToSubroutine)
            {
                successors = site.Continuations;
            }
            foreach (var next in successors)
            {
                pending.Enqueue(next);
            }
        }
        return false;
    }
}
