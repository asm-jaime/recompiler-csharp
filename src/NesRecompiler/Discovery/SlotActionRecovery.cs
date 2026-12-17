using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

public sealed partial class ExecutionMap
{
    internal List<SlotActionRoutine[]> SlotActionTraces { get; } = [];
}

internal sealed record SlotActionRoutine(TraceSite Entry, TraceSite[] Body, TraceSite[] Tail, TraceSite[] Callers,
    ushort State, ushort X, ushort Y, ushort Reset, byte Stride, byte Free, byte Active, byte Right, byte Up);

internal sealed class SlotActionRecovery
{
    public IEnumerable<SlotActionRoutine> Discover(ExecutionMap map)
    {
        var calls = new MovementRecovery();
        foreach (var entry in map.Sites)
        {
            if (entry.Code.Opcode != 0xAD ||
                entry.Next is not { Code.Opcode: 0xF0, Code.Operand: 64 } idle ||
                idle.At(idle.TakenPc) is not { Code.Opcode: 0x60 } exit ||
                idle.Next is not { Code.Opcode: 0xAD } first ||
                first.Next is not { Code.Opcode: 0xC9 } free ||
                free.Next is not { Code.Opcode: 0xD0, Code.Operand: 5 } occupied ||
                occupied.Next is not { Code.Opcode: 0xA2, Code.Operand: > 0 } stride ||
                stride.Next is not { Code.Opcode: 0x4C } jump ||
                occupied.At(occupied.TakenPc) is not { Code.Opcode: 0xAD } second ||
                second.Next is not { Code.Opcode: 0xC9 } compare || compare.Code.Operand != free.Code.Operand ||
                compare.Next is not { Code.Opcode: 0xD0, Code.Operand: 45 } busy ||
                busy.Next is not { Code.Opcode: 0xA2 } index || index.Code.Operand != stride.Code.Operand * 2 ||
                index.Next is not { Code.Opcode: 0xA9 } active || active.Code.Operand == free.Code.Operand ||
                jump.At(jump.Code.Operand) != active ||
                active.Next is not { Code.Opcode: 0x9D } state ||
                state.Code.Operand + stride.Code.Operand != first.Code.Operand ||
                state.Code.Operand + index.Code.Operand != second.Code.Operand ||
                state.Next is not { Code.Opcode: 0xAD } x ||
                x.Next is not { Code.Opcode: 0x18 } clear ||
                clear.Next is not { Code.Opcode: 0x69 } right ||
                right.Next is not { Code.Opcode: 0x9D } writeX || writeX.Code.Operand != x.Code.Operand ||
                writeX.Next is not { Code.Opcode: 0xAD } y ||
                y.Next is not { Code.Opcode: 0x38 } carry ||
                carry.Next is not { Code.Opcode: 0xE9 } up ||
                up.Next is not { Code.Opcode: 0x9D } writeY || writeY.Code.Operand != y.Code.Operand ||
                writeY.Next is not { Code.Opcode: 0xA9, Code.Operand: 0 } zero ||
                zero.Next is not { Code.Opcode: 0x9D } reset ||
                reset.Next is not { Code.Opcode: 0xA9, Code.Operand: 0 } consume ||
                consume.Next is not { Code.Opcode: 0x8D } request || request.Code.Operand != entry.Code.Operand ||
                request.Next is not { Code.Opcode: 0xA9 } sound ||
                sound.Next is not { Code.Opcode: 0x8D, Code.Operand: Ports.AudioStatus } port ||
                port.Next is not { Code.Opcode: 0xA9 } signal ||
                signal.Next is not { Code.Opcode: 0x8D } trigger || trigger.Next != exit ||
                entry.Pc / 8192 != exit.Pc / 8192)
            {
                continue;
            }
            var callers = calls.Callers(entry);
            var fields = new HashSet<int> { entry.Code.Operand, trigger.Code.Operand, x.Code.Operand, y.Code.Operand };
            foreach (var slot in new[] { stride.Code.Operand, index.Code.Operand })
            {
                fields.Add(state.Code.Operand + slot);
                fields.Add(x.Code.Operand + slot);
                fields.Add(y.Code.Operand + slot);
                fields.Add(reset.Code.Operand + slot);
            }
            if (callers.Length == 0 || fields.Count != 12 || fields.Any(field => field is >= 2048 or (>= 256 and < 512)))
            {
                continue;
            }
            TraceSite[] body = [entry, idle, first, free, occupied, stride, jump, second, compare, busy,
                index, active, state, x, clear, right, writeX, y, carry, up, writeY, zero, reset, consume, request];
            TraceSite[] tail = [sound, port, signal, trigger, exit];
            if (!body.Concat(tail).All(site => (site == port || site.DeviceAccesses == 0) &&
                map.Visited[site.Code].Count == 1 &&
                site.Code.ProgramOffset == entry.Code.ProgramOffset + site.Pc - entry.Pc &&
                (site.Code.OperandOffset is null || site.Code.OperandOffset == site.Code.ProgramOffset + 1) &&
                (site.Code.HighOffset is null || site.Code.HighOffset == site.Code.ProgramOffset + 2)))
            {
                continue;
            }
            if (busy.At(busy.TakenPc) != exit &&
                (busy.Successors.Any(site => site.Pc == busy.TakenPc) ||
                !map.SlotActionTraces.SelectMany(trace => trace).Any(other =>
                    Matches(other.Body, body) && Matches(other.Tail, tail))))
            {
                continue;
            }
            yield return new SlotActionRoutine(entry, body, tail, callers, state.Code.Operand, x.Code.Operand,
                y.Code.Operand, reset.Code.Operand, (byte)stride.Code.Operand, (byte)free.Code.Operand,
                (byte)active.Code.Operand, (byte)right.Code.Operand, (byte)up.Code.Operand);
        }
    }

    private bool Matches(TraceSite[] other, TraceSite[] sites) =>
        other.Length == sites.Length && other.Zip(sites).All(pair =>
            pair.First.Pc == pair.Second.Pc && pair.First.Code == pair.Second.Code);
}
