using System.Linq.Expressions;

namespace Ps1Recompiler.Runtime.Processor;

public sealed record BlockPlan(uint Address, uint[] Words, int Cost, Expression<Func<Cpu, uint>> Body);

public sealed record Block(uint Address, int Length, ulong Fingerprint, int Cost, Func<Cpu, uint> Run, bool FromDisc, bool Loops = false);

public sealed class CodeFingerprint
{
    public const ulong Seed = 0xCBF29CE484222325;

    public ulong Append(ulong value, uint word)
    {
        return (value ^ word) * 0x100000001B3;
    }

    public ulong Compute(IEnumerable<uint> words)
    {
        return words.Aggregate(Seed, Append);
    }
}
