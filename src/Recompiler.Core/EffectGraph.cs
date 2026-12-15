namespace Recompiler.Core;

public enum EffectKind { Opaque, Jump, Call, Return, TestZero, BranchIfZero, BranchIfNotZero, Add, PrepareCarry, ChangeRegister, Store, Constant, Push, Pop,
    Mask, ShiftLeft, LoadPointer, Copy, AddRegisters, Compare, ConditionalBranch }
public enum ByteOrder { LittleEndian, BigEndian }
[Flags]
public enum ConditionFlag { None = 0, Zero = 1, Negative = 2, Carry = 4, Overflow = 8, Extend = 16 }
public enum MemoryEffect { Read, Write, StackRead, StackWrite }

public sealed record MemoryField(string? BaseRegister, int Offset, string? Index, int IndexBits, int Bits,
    ByteOrder Order, int Alignment)
{
    public int BaseBits { get; init; }
    public bool MayAliasStack { get; init; } = true;
}

public sealed record InstructionEffect(uint Address, uint Next, IReadOnlyList<int> MappedBytes,
    EffectKind Kind, uint? Target = null, MemoryField? Field = null, int Delta = 0)
{
    public string? Register { get; init; }
    public string? InputRegister { get; init; }
    public int RegisterBits { get; init; }
    public uint? Literal { get; init; }
    public bool? Carry { get; init; }
    public SampleRead? Sample { get; init; }
    public BitCheck? Check { get; init; }
    public ConditionFlag ReadsFlags { get; init; }
    public ConditionFlag WritesFlags { get; init; }

    public IReadOnlyList<MemoryEffect> Accesses => Kind switch
    {
        EffectKind.TestZero or EffectKind.LoadPointer => [MemoryEffect.Read],
        EffectKind.Store => [MemoryEffect.Write],
        EffectKind.Add => [MemoryEffect.Read, MemoryEffect.Write],
        EffectKind.Call or EffectKind.Push => [MemoryEffect.StackWrite],
        EffectKind.Return or EffectKind.Pop => [MemoryEffect.StackRead],
        _ when Sample != null => [MemoryEffect.Read],
        _ => []
    };
}

public sealed class EffectGraph(IEnumerable<InstructionEffect> instructions)
{
    private readonly Dictionary<uint, InstructionEffect> unique = instructions.GroupBy(site => site.Address)
        .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());

    public IEnumerable<InstructionEffect> Sites => unique.Values;

    public InstructionEffect? At(uint address) => unique.GetValueOrDefault(address);
}
