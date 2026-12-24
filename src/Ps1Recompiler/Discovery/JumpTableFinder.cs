using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Discovery;

public sealed class JumpTableFinder
{
    private const int MaximumTable = 512;

    public JumpTable? Find(ICodeImage image, BlockPlan block, Func<uint, bool> isCode)
    {
        if (block.Words.Length < 2 || new Instruction(block.Words[^2]) is not { Operation: 0, Function: 8, Source: not 31 } jump)
        {
            return null;
        }

        var values = new RegisterValues();
        for (var index = 0; index < block.Words.Length - 2; index++)
        {
            var instruction = new Instruction(block.Words[index]);
            if (instruction.Operation == 35 && instruction.Target == jump.Source && values.Access(instruction) is { Stride: 4 } table)
            {
                var targets = new List<uint>();
                while (targets.Count < MaximumTable && image.ReadWord(table.Address + (uint)targets.Count * 4) is { } target && isCode(target))
                {
                    targets.Add(target);
                }

                if (targets.Count > 0)
                {
                    return new JumpTable(table.Address, block.Address + (uint)(block.Words.Length - 2) * 4, [.. targets]);
                }
            }

            values.Apply(instruction);
        }

        return null;
    }
}
