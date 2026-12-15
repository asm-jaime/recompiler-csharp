using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed class TraceSite(Instruction instruction, ushort pc)
{
    public Instruction Code { get; } = instruction;
    public ushort Pc { get; } = pc;
    public long Visits { get; set; }
    public long DeviceAccesses { get; set; }
    public ushort NextPc => (ushort)(Pc + Code.NextAddress - Code.Address);
    public ushort TakenPc => (ushort)(NextPc + (sbyte)Code.Operand);
    public string Id => $"{Code.ProgramOffset:X5}_{Pc:X4}";
    public List<TraceSite> Successors { get; } = [];
    public List<TraceSite> Predecessors { get; } = [];
    public Dictionary<byte, (int Frame, byte X, byte Y)> Examples { get; } = [];

    public HashSet<TraceSite> Continuations { get; } = [];
    public HashSet<TraceSite> ActiveCalls { get; } = [];
    public HashSet<TraceSite> Callers { get; } = [];
    public Dictionary<(byte Index, TraceSite Target), int> Destinations { get; } = [];
    public List<(int Frame, byte Result, byte[] Page)> Returns { get; } = [];

    public TraceSite? At(ushort target)
    {
        TraceSite? found = null;
        foreach (var site in Successors)
        {
            if (site.Pc == target)
            {
                if (found != null)
                {
                    return null;
                }
                found = site;
            }
        }
        return found;
    }

    public TraceSite? Next => At(NextPc);

    public void Link(TraceSite target)
    {
        if (!Successors.Contains(target))
        {
            Successors.Add(target);
            target.Predecessors.Add(this);
        }
    }

    public IEnumerable<TraceSite> Block()
    {
        var site = this;
        do
        {
            yield return site;
            if (site.Code.Mode == AddressMode.Relative || site.Code.Operation is Operation.JumpAbsolute
                or Operation.JumpIndirect or Operation.JumpToSubroutine or Operation.Break
                or Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt)
            {
                yield break;
            }
            site = site.Next;
        }
        while (site != null && site != this && site.Predecessors.Count == 1);
    }
}

public sealed partial class ExecutionMap
{
    private readonly Dictionary<(CodeLocation, ushort), TraceSite> sites = [];
    private TraceSite? site;
    private readonly TraceSite?[] calls = new TraceSite?[256];
    private byte returnStack;
    internal IEnumerable<TraceSite> Sites => sites.Values.OrderBy(item => item.Code.ProgramOffset).ThenBy(item => item.Pc);

    private void Follow(Instruction instruction, ushort pc)
    {
        var key = (instruction.Location, pc);
        if (!sites.TryGetValue(key, out var next))
        {
            next = new TraceSite(instruction, pc);
            sites.Add(key, next);
        }
        next.Visits++;
        if (site?.Code.Operation == ReturnFromSubroutine)
        {
            site.Destinations.TryAdd((registers.Y, next), frame);
            if (calls[returnStack] is { } call && call.NextPc == pc)
            {
                call.Continuations.Add(next);
                next.Callers.Add(call);
                if (instruction is { Operation: ShiftLeft, Mode: AddressMode.Accumulator } && next.Returns.Count < 1024)
                {
                    var page = new byte[256];
                    for (ushort address = 0; address < page.Length; address++)
                    {
                        page[address] = console.Peek(address);
                    }
                    next.Returns.Add((frame, registers.Accumulator, page));
                }
            }
            calls[returnStack] = null;
        }
        if (instruction is { Operation: LoadX or StoreAccumulatorZeroPage, Mode: AddressMode.ZeroPage } &&
            calls[registers.StackPointer] is { } activeCall)
        {
            next.ActiveCalls.Add(activeCall);
        }
        if (instruction.Operation == JumpToSubroutine)
        {
            calls[unchecked((byte)(registers.StackPointer - 2))] = next;
        }
        if (instruction.Operation == ReturnFromSubroutine)
        {
            returnStack = registers.StackPointer;
        }
        if (site != null && site.Code.Operation != ReturnFromInterrupt)
        {
            site.Link(next);
        }
        site = next;
    }
}
