using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed record MemorySite(uint Instruction, uint Function, uint Address, int Stride, int Width, bool Write);

public sealed class MemorySites
{
    private const uint RamStart = 0x80000000;
    private const uint RamEnd = 0x80200000;

    public IEnumerable<MemorySite> Read(ProgramMap program)
    {
        var seen = new HashSet<uint>();
        foreach (var block in program.Blocks.Values)
        {
            var values = new RegisterValues();
            for (var index = 0; index < block.Words.Length; index++)
            {
                var address = block.Address + (uint)index * 4;
                var instruction = new Instruction(block.Words[index]);
                if (Width(instruction) is { } width && values.Access(instruction) is { Address: >= RamStart and < RamEnd } place && seen.Add(address))
                {
                    yield return new MemorySite(address, program.FunctionOf(address), place.Address, place.Stride, width, instruction.Operation >= 40);
                }

                values.Apply(instruction);
            }
        }
    }

    public int? Width(Instruction instruction)
    {
        return instruction.Operation switch
        {
            32 or 36 or 40 => 1,
            33 or 37 or 41 => 2,
            35 or 43 => 4,
            _ => null
        };
    }
}
