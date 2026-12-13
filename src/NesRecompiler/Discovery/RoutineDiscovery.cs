using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

internal sealed class RoutineDiscovery
{
    public IReadOnlyList<Instruction> Discover(NromCartridge cartridge)
    {
        var decoder = new InstructionDecoder(cartridge);
        var visited = new HashSet<CodeLocation>();
        var instructions = new List<Instruction>();
        var pending = new Stack<ushort>();
        pending.Push(cartridge.ResetVector);
        while (pending.TryPop(out var address))
        {
            var instruction = decoder.Decode(address);
            if (!visited.Add(instruction.Location))
            {
                continue;
            }
            instructions.Add(instruction);
            if (instruction.Operation == Operation.ReturnFromSubroutine)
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
            if (instruction.Operation == Operation.BranchIfPositive)
            {
                pending.Push((ushort)(instruction.NextAddress + (sbyte)instruction.Operand));
            }
            pending.Push(instruction.NextAddress);
        }
        return instructions;
    }
}
