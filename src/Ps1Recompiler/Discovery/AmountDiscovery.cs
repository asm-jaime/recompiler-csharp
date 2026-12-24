using Ps1Recompiler.Runtime.Processor;
using Recompiler.Core;

namespace Ps1Recompiler.Discovery;

public sealed class AmountDiscovery : IAnalysisPass<ProgramMap, DataFinding>
{
    private readonly MemorySites sites = new();

    public IEnumerable<DataFinding> Discover(ProgramMap program)
    {
        var effects = program.Blocks.Values.SelectMany(Effects).DistinctBy(effect => effect.Address);
        return new RegisterUpdateRecovery().Discover(new EffectGraph(effects)).Select(update => new AmountUpdate(update));
    }

    private IEnumerable<InstructionEffect> Effects(BasicBlock block)
    {
        var values = new RegisterValues();
        var loaded = new Dictionary<int, int>();
        for (var index = 0; index < block.Words.Length; index++)
        {
            var instruction = new Instruction(block.Words[index]);
            if (instruction.IsBranch)
            {
                yield break;
            }

            var address = block.Address + (uint)index * 4;
            var next = Next(block, index);
            var bits = sites.Width(instruction) * 8;
            if (bits is { } size && values.Access(instruction) is { Stride: 0 } place)
            {
                var kind = EffectKind.TestZero;
                if (instruction.Operation >= 40)
                {
                    kind = EffectKind.Store;
                }

                yield return new InstructionEffect(address, next, [], kind, Field: new MemoryField(null, (int)place.Address, null, 0, size, ByteOrder.LittleEndian, size / 8))
                {
                    Register = $"r{instruction.Target}",
                    RegisterBits = size
                };
            }

            if (instruction is { Operation: 9 } && instruction.Source == instruction.Target && loaded.TryGetValue(instruction.Target, out var width) &&
                Math.Abs((long)(int)instruction.SignedImmediate) < 1L << width)
            {
                yield return new InstructionEffect(address, next, [], EffectKind.ChangeRegister, Delta: (int)instruction.SignedImmediate)
                {
                    Register = $"r{instruction.Target}",
                    RegisterBits = width
                };
            }

            foreach (var register in loaded.Keys.Where(instruction.Writes).ToArray())
            {
                loaded.Remove(register);
            }

            if (bits is { } loadedBits && instruction.Operation < 40)
            {
                loaded[instruction.Target] = loadedBits;
            }

            values.Apply(instruction);
        }
    }

    private uint Next(BasicBlock block, int index)
    {
        index++;
        while (index < block.Words.Length && new Instruction(block.Words[index]) is ({ Word: 0 } or { Operation: 15, Target: 1 }))
        {
            index++;
        }

        return block.Address + (uint)index * 4;
    }
}
