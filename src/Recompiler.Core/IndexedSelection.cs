namespace Recompiler.Core;

public sealed record TableSelection(int Table, int[] Offsets, int Stride);

public sealed class IndexedSelection(EffectGraph graph, DefinitionFlow flow)
{
    public TableSelection? Before(uint consumer, string register)
    {
        if (Single(flow.RegisterBefore(consumer, register, 32)) is not
            { Kind: EffectKind.ShiftLeft, Literal: > 0 and < 16 } shift)
        {
            return null;
        }
        var address = shift.Address;
        var seen = new HashSet<uint>();
        var value = Single(flow.RegisterBefore(address, register, 16));
        if (value is { Kind: EffectKind.Copy, RegisterBits: 16 } &&
            Single(flow.RegisterBefore(value.Address, register, 32)) is not { Kind: EffectKind.Constant, Literal: 0 })
        {
            return null;
        }
        while (value is { Kind: EffectKind.Copy, InputRegister: { } input } && seen.Add(value.Address))
        {
            register = input;
            value = Single(flow.RegisterBefore(value.Address, register, 16));
        }
        if (value is not { Kind: EffectKind.AddRegisters, InputRegister: { } selector } ||
            Single(flow.RegisterBefore(value.Address, selector, 16)) is not { Kind: EffectKind.Mask, Literal: 255 } mask ||
            Single(flow.RegisterBefore(mask.Address, selector, 8)) is not
                { Kind: EffectKind.TestZero, Field: { Bits: 8, Index: not null } field } lookup ||
            Single(flow.BaseBefore(lookup.Address)) is not { Kind: EffectKind.Constant, Literal: { } table })
        {
            return null;
        }
        var additions = flow.RegisterBefore(value.Address, register, 16);
        var offsets = new HashSet<int>();
        if (additions.NeedsInput)
        {
            return null;
        }
        foreach (var source in additions.Sources)
        {
            if (graph.At(source) is not { Kind: EffectKind.Constant, Literal: <= ushort.MaxValue } constant)
            {
                return null;
            }
            offsets.Add((int)constant.Literal.Value);
        }
        return new TableSelection((int)table + field.Offset, offsets.Order().ToArray(), 1 << (int)shift.Literal.Value);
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
