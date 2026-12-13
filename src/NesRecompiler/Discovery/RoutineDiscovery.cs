using NesRecompiler.Decoding;
using NesRecompiler.Runtime;

namespace NesRecompiler.Discovery;

internal sealed class RoutineDiscovery
{
    public IReadOnlyList<Instruction> Discover(NromCartridge cartridge)
    {
        var decoder = new InstructionDecoder(cartridge);
        var visited = new HashSet<ushort>();
        var instructions = new List<Instruction>();
        var address = cartridge.ResetVector;
        while (visited.Add(address))
        {
            var instruction = decoder.Decode(address);
            instructions.Add(instruction);
            address = instruction.Operation switch
            {
                Operation.JumpAbsolute => instruction.Operand,
                Operation.LoadAccumulatorImmediate or Operation.StoreAccumulatorZeroPage => (ushort)(address + 2),
                _ => throw new NotSupportedException(instruction.Operation.ToString())
            };
        }
        return instructions;
    }
}
