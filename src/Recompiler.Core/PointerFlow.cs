namespace Recompiler.Core;

public sealed record PointerSource(int? Entry, uint Address);

public sealed class PointerFlow(EffectGraph graph, DefinitionFlow flow, byte[] image)
{
    public IReadOnlyList<PointerSource> Before(uint consumer, string register, int bits)
    {
        if (Single(flow.RegisterBefore(consumer, register, bits)) is not { } site)
        {
            return [];
        }
        if (site is { Kind: EffectKind.Constant, Literal: { } direct })
        {
            return [new PointerSource(null, direct)];
        }
        if (site is not { Kind: EffectKind.LoadPointer, Field: { Bits: 32 } field } ||
            Single(flow.BaseBefore(site.Address)) is not { Kind: EffectKind.Constant, Literal: { } start } ||
            Single(flow.IndexBefore(site.Address)) is not { } index)
        {
            return [];
        }
        var pointers = new List<PointerSource>();
        foreach (var offset in Offsets(index))
        {
            long displacement = field.IndexBits switch
            {
                16 => (short)offset,
                _ => (int)offset
            };
            var address = start + field.Offset + displacement;
            if (address < 0 || address > image.Length - 4 || address % field.Alignment != 0)
            {
                return [];
            }
            var bytes = image.AsSpan((int)address, 4);
            var pointer = field.Order switch
            {
                ByteOrder.BigEndian => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes),
                _ => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes)
            };
            pointers.Add(new PointerSource((int)address, pointer));
        }
        return pointers;
    }

    private IEnumerable<uint> Offsets(InstructionEffect index)
    {
        if (index is { Kind: EffectKind.ShiftLeft, Register: { } shifted, Literal: { } count } &&
            Single(flow.RegisterBefore(index.Address, shifted, index.RegisterBits)) is
                { Kind: EffectKind.Mask or EffectKind.Constant } prior)
        {
            foreach (var offset in Offsets(prior))
            {
                yield return offset << (int)count;
            }
        }
        if (index is { Kind: EffectKind.Constant, Literal: { } value })
        {
            yield return value;
        }
        if (index is not { Kind: EffectKind.Mask, Register: { } register, Literal: { } mask })
        {
            yield break;
        }
        var before = flow.RegisterBefore(index.Address, register, index.RegisterBits);
        if (Single(before) is { Kind: EffectKind.Constant, Literal: { } input })
        {
            yield return input & mask;
            yield break;
        }
        if (before.Sources.Count > 1 || System.Numerics.BitOperations.PopCount(mask) > 12)
        {
            yield break;
        }
        for (var subset = mask; ; subset = (subset - 1) & mask)
        {
            yield return subset;
            if (subset == 0)
            {
                yield break;
            }
        }
    }

    private InstructionEffect? Single(Definitions definitions)
    {
        if (definitions.NeedsInput || definitions.Sources.Count != 1)
        {
            return null;
        }
        return graph.At(definitions.Sources.Single());
    }
}
