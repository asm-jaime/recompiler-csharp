using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

internal sealed class RoutineDiscovery
{
    public IReadOnlyList<Instruction> Discover(NromCartridge cartridge, IEnumerable<ushort> entries)
    {
        var decoder = new InstructionDecoder(cartridge);
        var visited = new HashSet<CodeLocation>();
        var instructions = new List<Instruction>();
        var pending = new Stack<ushort>(entries);
        pending.Push(cartridge.ResetVector);
        while (pending.TryPop(out var address))
        {
            var instruction = decoder.Decode(address);
            if (!visited.Add(instruction.Location))
            {
                continue;
            }
            instructions.Add(instruction);
            if (instruction.Operation is Operation.ReturnFromSubroutine or Operation.ReturnFromInterrupt
                or Operation.JumpIndirect or Operation.Break)
            {
                continue;
            }
            if (instruction.Operation == Operation.JumpToSubroutine)
            {
                pending.Push(instruction.NextAddress);
                pending.Push(instruction.Operand);
                continue;
            }
            if (instruction.Operation == Operation.JumpAbsolute)
            {
                pending.Push(instruction.Operand);
                continue;
            }
            if (instruction.Mode == AddressMode.Relative)
            {
                pending.Push((ushort)(instruction.NextAddress + (sbyte)instruction.Operand));
            }
            pending.Push(instruction.NextAddress);
        }
        return instructions;
    }
}
