using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    internal List<MovementRoutine[]> MovementTraces { get; } = [];

    public void RunMovementTrace(IRecompiledProgram program, int frames, IReadOnlyDictionary<int, byte> buttons,
        IReadOnlyDictionary<int, byte>? second = null, IReadOnlyDictionary<int, SuborKeys>? keyboard = null,
        IReadOnlySet<int>? resets = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        var replay = new ExecutionMap(cartridge, candidates.Values.SelectMany(group => group).ToArray());
        replay.TraceFrames(program, frames, buttons, second, keyboard, resets);
        MovementTraces.Add(new MovementRecovery().Discover(replay).ToArray());
        SlotActionTraces.Add(new SlotActionRecovery().Discover(replay).ToArray());
    }
}

internal abstract record MovementBoundary(TraceSite[] Sites);
internal sealed record StopAtBoundary() : MovementBoundary([]);
internal sealed record ChangeOffset(TraceSite Jump, TraceSite Update) : MovementBoundary([Jump, Update]);
internal sealed record ShiftObjects(ushort First, ushort Stride, ushort End, TraceSite[] Loop) : MovementBoundary(Loop);

internal sealed record MovementRoutine(TraceSite Entry, ushort Position, ushort Limit, bool Increasing,
    MovementBoundary Boundary, TraceSite[] Body, TraceSite[] Callers);

internal sealed class MovementRecovery
{
    public IEnumerable<MovementRoutine> Discover(ExecutionMap map)
    {
        foreach (var entry in map.Sites)
        {
            if (entry.Code is not { Opcode: 0xAD, Operand: < 2048 } ||
                entry.Next is not { Code.Opcode: 0xF0 } idle ||
                idle.At(idle.TakenPc) is not { Code.Opcode: 0x60 } exit ||
                idle.Next is not { Code.Opcode: 0xAD, Code.Operand: < 2048 } load || load.Code.Operand == entry.Code.Operand ||
                load.Next is not { Code.Opcode: 0xC9 } limit ||
                limit.Next is not { } edge ||
                edge.Next is not { } move || move.Code.Operand != load.Code.Operand ||
                (edge.Code.Opcode, move.Code.Opcode) is not ((0x90, 0xCE) or (0xB0, 0xEE)) ||
                entry.Pc / 8192 != exit.Pc / 8192 ||
                Boundary(entry.Code.Operand, edge, move, exit) is not { } boundary)
            {
                continue;
            }
            var callers = Callers(entry);
            TraceSite[] body = [entry, idle, load, limit, edge, move, .. boundary.Sites, exit];
            if (callers.Length > 0 && body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return new MovementRoutine(entry, load.Code.Operand, limit.Code.Operand, move.Code.Opcode == 0xEE,
                    boundary, body, callers);
            }
        }
    }

    private MovementBoundary? Boundary(ushort request, TraceSite edge, TraceSite move, TraceSite exit)
    {
        var target = edge.At(edge.TakenPc);
        if (edge.Code.Operand == 3 && target == exit && move.Next == exit)
        {
            return new StopAtBoundary();
        }
        if (edge.Code.Operand != 6 || target is null || move.Next is not { Code.Opcode: 0x4C } jump ||
            jump.Code.Operand != exit.Pc || jump.At(exit.Pc) != exit)
        {
            return null;
        }
        var position = move.Code.Operand;
        if (target.Code.Opcode == move.Code.Opcode && target.Next == exit &&
            target.Code.Operand < 2048 && target.Code.Operand != position && target.Code.Operand != request)
        {
            return new ChangeOffset(jump, target);
        }
        if (target.Code.Opcode != 0xA2 ||
            target.Next is not { } shift || shift.Code.Operand != position ||
            (move.Code.Opcode, shift.Code.Opcode) is not ((0xCE, 0xFE) or (0xEE, 0xDE)) ||
            shift.Next is not { Code.Opcode: 0x8A } index ||
            index.Next is not { Code.Opcode: 0x18 } clear ||
            clear.Next is not { Code.Opcode: 0x69 } stride ||
            stride.Next is not { Code.Opcode: 0xAA } advance ||
            advance.Next is not { Code.Opcode: 0xE0 } end ||
            end.Next is not { Code.Opcode: 0xD0 } repeat || repeat.At(repeat.TakenPc) != shift || repeat.Next != exit ||
            !IndependentFields(request, position, target.Code.Operand, stride.Code.Operand, end.Code.Operand))
        {
            return null;
        }
        return new ShiftObjects(target.Code.Operand, stride.Code.Operand, end.Code.Operand,
            [jump, target, shift, index, clear, stride, advance, end, repeat]);
    }

    public TraceSite[] Callers(TraceSite entry) => entry.Predecessors.Where(site =>
        site.Code.Operation == Operation.JumpToSubroutine && site.Code.Operand == entry.Pc &&
        site.Successors.Count == 1).ToArray();

    private bool IndependentFields(int request, int position, int first, int stride, int end)
    {
        if (first == 0 || first >= end || stride == 0 ||
            (end - first) % stride != 0 || position + end - stride >= 2048)
        {
            return false;
        }
        for (var index = first; index < end; index += stride)
        {
            if (request == position + index)
            {
                return false;
            }
        }
        return true;
    }
}
