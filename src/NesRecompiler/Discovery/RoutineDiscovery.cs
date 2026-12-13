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
        var address = cartridge.ResetVector;
        while (true)
        {
            var instruction = decoder.Decode(address);
            if (!visited.Add(instruction.Location))
            {
                return instructions;
            }
            instructions.Add(instruction);
            address = instruction.Operation switch
            {
                Operation.SetInterruptDisable or Operation.ClearDecimal => (ushort)(address + 1),
                Operation.StoreAccumulatorAbsolute or Operation.LoadAccumulatorAbsolute => (ushort)(address + 3),
                Operation.JumpAbsolute => instruction.Operand,
                Operation.LoadAccumulatorImmediate or Operation.LoadXImmediate or
                    Operation.StoreAccumulatorZeroPage => (ushort)(address + 2),
                _ => throw new NotSupportedException(instruction.Operation.ToString())
            };
        }
    }
}
