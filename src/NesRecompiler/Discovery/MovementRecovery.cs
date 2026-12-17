using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    internal List<MovementRoutine[]> MovementTraces { get; } = [];

    public void RunMovementTrace(IRecompiledProgram program, int frames, IReadOnlyDictionary<int, byte> buttons,
        IReadOnlyDictionary<int, byte>? second = null, IReadOnlyDictionary<int, SuborKeys>? keyboard = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        var replay = new ExecutionMap(cartridge, candidates.Values.SelectMany(group => group).ToArray());
        replay.TraceFrames(program, frames, buttons, second, keyboard);
        MovementTraces.Add(new MovementRecovery().Discover(replay).ToArray());
    }
}

internal sealed record MovementRoutine(TraceSite Entry, ushort Position, ushort Limit, bool Increasing,
    ushort First, ushort Stride, ushort End, TraceSite[] Body, TraceSite[] Callers);

internal sealed class MovementRecovery
{
    public IEnumerable<MovementRoutine> Discover(ExecutionMap map)
    {
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xAD ||
                entry.Next is not { Code.Opcode: 0xF0, Code.Operand: 27 } idle ||
                idle.At(idle.TakenPc) is not { Code.Opcode: 0x60 } exit ||
                idle.Next is not { Code.Opcode: 0xAD } load ||
                load.Next is not { Code.Opcode: 0xC9 } limit ||
                limit.Next is not { Code.Operand: 6 } edge ||
                edge.Next is not { } move || move.Code.Operand != load.Code.Operand ||
                move.Next is not { Code.Opcode: 0x4C } jump || jump.Code.Operand != exit.Pc || jump.At(exit.Pc) != exit ||
                edge.At(edge.TakenPc) is not { Code.Opcode: 0xA2 } first ||
                first.Next is not { } shift || shift.Code.Operand != load.Code.Operand ||
                (edge.Code.Opcode, move.Code.Opcode, shift.Code.Opcode) is not ((0x90, 0xCE, 0xFE) or (0xB0, 0xEE, 0xDE)) ||
                shift.Next is not { Code.Opcode: 0x8A } index ||
                index.Next is not { Code.Opcode: 0x18 } clear ||
                clear.Next is not { Code.Opcode: 0x69 } stride ||
                stride.Next is not { Code.Opcode: 0xAA } advance ||
                advance.Next is not { Code.Opcode: 0xE0 } end ||
                end.Next is not { Code.Opcode: 0xD0 } repeat || repeat.At(repeat.TakenPc) != shift || repeat.Next != exit)
            {
                continue;
            }
            var callers = Callers(entry);
            if (callers.Length == 0 || entry.Pc / 8192 != exit.Pc / 8192 ||
                !IndependentFields(entry.Code.Operand, load.Code.Operand, first.Code.Operand, stride.Code.Operand, end.Code.Operand))
            {
                continue;
            }
            TraceSite[] body = [entry, idle, load, limit, edge, move, jump, first, shift, index, clear, stride, advance, end, repeat, exit];
            if (body.All(site => site.DeviceAccesses == 0 && map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                yield return new MovementRoutine(entry, load.Code.Operand, limit.Code.Operand, move.Code.Opcode == 0xEE,
                    first.Code.Operand, stride.Code.Operand, end.Code.Operand, body, callers);
            }
        }
    }

    public TraceSite[] Callers(TraceSite entry) => entry.Predecessors.Where(site =>
        site.Code.Operation == Operation.JumpToSubroutine && site.Code.Operand == entry.Pc &&
        site.Successors.Count == 1).ToArray();

    private bool IndependentFields(int request, int position, int first, int stride, int end)
    {
        if (request >= 2048 || request == position || first == 0 || first >= end || stride == 0 ||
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
