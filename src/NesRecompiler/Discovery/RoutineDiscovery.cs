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
        var origins = new Dictionary<ushort, ushort>();
        pending.Push(cartridge.ResetVector);
        while (pending.TryPop(out var address))
        {
            Instruction instruction;
            try
            {
                instruction = decoder.Decode(address);
            }
            catch (NotSupportedException error) when (origins.ContainsKey(address))
            {
                var route = new Stack<string>();
                while (route.Count < 8 && origins.TryGetValue(address, out var previous))
                {
                    route.Push($"${previous:X4}");
                    address = previous;
                }
                throw new NotSupportedException($"{error.Message} Static path via {string.Join(" -> ", route)}. Try --trace for embedded data.", error);
            }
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
                Follow(instruction.NextAddress);
                Follow(instruction.Operand);
                continue;
            }
            if (instruction.Operation == Operation.JumpAbsolute)
            {
                Follow(instruction.Operand);
                continue;
            }
            if (instruction.Mode == AddressMode.Relative)
            {
                var target = (ushort)(instruction.NextAddress + (sbyte)instruction.Operand);
                Follow(target);
            }
            Follow(instruction.NextAddress);

            void Follow(ushort target)
            {
                if (!origins.ContainsKey(target) && target != cartridge.ResetVector)
                {
                    origins.Add(target, address);
                }
                pending.Push(target);
            }
        }
        return instructions;
    }
}
