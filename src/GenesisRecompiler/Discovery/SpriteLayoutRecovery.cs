using GenesisRecompiler.Decoding;
using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler;

internal sealed record SpriteLayout(uint PointerTable, uint FrameTable, uint Call, uint Transfer, uint Store,
    int Tile, int Count, int Columns, int Rows)
{
    public uint? Flags { get; init; }
    public TableSelection? Selector { get; init; }
}

internal sealed class SpriteLayoutRecovery
{
    private sealed record Selection(uint Table, int Index, int Scale = 1, int Tile = 0, int Flags = -1);

    public IEnumerable<SpriteLayout> Discover(RoutineMap map)
    {
        var effects = new GenesisEffects().LiftResources(map);
        foreach (var routine in map.Routines)
        {
            var code = routine.Instructions;
            for (var index = 0; index + 8 < code.Count; index++)
            {
                if (code[index] is not { Operation: Operation.MoveAddress, Size: OperandSize.Long,
                    Source: { Mode: AddressingMode.Immediate } table, Destination: { } pointer } ||
                    code[index + 1] is not { Operation: Operation.Move, Size: OperandSize.Long,
                        Source: { Mode: AddressingMode.Indexed } lookup,
                        Destination: { Mode: AddressingMode.PreDecrement, Register: 7 } } ||
                    lookup.Register != pointer.Register ||
                    code[index + 2] is not { Operation: Operation.PushEffectiveAddress,
                        Source: { Mode: AddressingMode.Displacement, Register: < 7 } buffer } ||
                    !Call(code[index + 3]) ||
                    ConstantArgument(code[index + 4]) is not int count || count is <= 0 or > 2048 ||
                    ConstantArgument(code[index + 5]) is not int tile || tile < 0 || tile + count > 2048 ||
                    code[index + 6].Operation != Operation.PushEffectiveAddress || code[index + 6].Source != buffer ||
                    !Call(code[index + 7]) ||
                    Enumerable.Range(index, 8).Any(i => code[i].Next != code[i + 1].Address))
                {
                    continue;
                }
                if (Layout(code, index + 8, tile, count) is { } layout)
                {
                    yield return layout with
                    {
                        Selector = Selector(effects, code, index, lookup),
                        PointerTable = (uint)(table.Value + lookup.Displacement),
                        Call = code[index + 3].Address,
                        Transfer = code[index + 7].Address
                    };
                }
            }
        }
    }

    private TableSelection? Selector(EffectGraph effects, IReadOnlyList<Instruction> code, int index, Operand lookup)
    {
        if (lookup.IndexRegister >= 8 || !lookup.LongIndex)
        {
            return null;
        }
        var consumer = code[index + 1].Address;
        for (var start = index - 2; start >= 0 && start >= index - 32; start--)
        {
            if (code[start] is not { Operation: Operation.MoveAddress, Source.Mode: AddressingMode.Immediate } ||
                code[start + 1] is not { Operation: Operation.Move, Size: OperandSize.Byte, Source.Mode: AddressingMode.Indexed })
            {
                continue;
            }
            var flow = new DefinitionFlow(effects, code[start].Address, consumer);
            if (new IndexedSelection(effects, flow).Before(consumer, $"D{lookup.IndexRegister}") is { Stride: 4 } selection)
            {
                return selection;
            }
        }
        return null;
    }

    private bool Call(Instruction site) => site.Operation == Operation.BranchToSubroutine ||
        site.Operation == Operation.JumpToSubroutine && new StaticOperands().Address(site.Source).HasValue;

    private int? ConstantArgument(Instruction site) => site switch
    {
        { Operation: Operation.PushEffectiveAddress, Source: { Mode: AddressingMode.AbsoluteShort or AddressingMode.AbsoluteLong } operand }
            => (int)operand.Value,
        _ => null
    };

    private int WordIndex(IReadOnlyList<Instruction> code, int index)
    {
        if (index < 3 || code[index].Source is not { Mode: AddressingMode.Indexed } lookup ||
            code[index - 1] is not { Operation: Operation.MoveAddress, Source.Mode: AddressingMode.Immediate, Destination: { } address } ||
            address.Register != lookup.Register ||
            code[index - 2] is not { Operation: Operation.Add, Size: OperandSize.Word, Source: { Mode: AddressingMode.DataRegister } add } twice ||
            twice.Destination != add || add.Register != lookup.IndexRegister ||
            code[index - 3] is not { Operation: Operation.Move, Size: OperandSize.Word, Source: { Mode: AddressingMode.DataRegister } input } copy ||
            copy.Destination != add || Enumerable.Range(index - 3, 3).Any(i => code[i].Next != code[i + 1].Address))
        {
            return -1;
        }
        return input.Register;
    }

    private uint? Flags(IReadOnlyList<Instruction> code, int start, Selection selection)
    {
        if (selection.Index < 0 || selection.Flags < 0)
        {
            return null;
        }
        for (var index = start - 9; index >= 3 && index >= start - 40; index--)
        {
            if (code[index].Destination is not { Mode: AddressingMode.DataRegister } target || target.Register != selection.Flags)
            {
                continue;
            }
            if (code[index] is { Operation: Operation.Move, Size: OperandSize.Word } && WordIndex(code, index) == selection.Index)
            {
                return (uint)(code[index - 1].Source!.Value + code[index].Source!.Displacement);
            }
            break;
        }
        return null;
    }

    private SpriteLayout? Layout(IReadOnlyList<Instruction> code, int start, int tile, int count)
    {
        var bases = new Dictionary<int, uint>();
        var selections = new Dictionary<int, Selection>();
        var record = -1;
        var size = -1;
        for (var index = start; index < code.Count && index < start + 32; index++)
        {
            var site = code[index];
            if (code[index - 1].Next != site.Address || site.Destination is not { } target || site.Source is not { } source)
            {
                break;
            }
            var register = target.Register;
            if (site is { Operation: Operation.MoveAddress, Size: OperandSize.Long } && source.Mode == AddressingMode.Immediate)
            {
                bases[register] = source.Value;
                continue;
            }
            if (target.Mode == AddressingMode.DataRegister)
            {
                var prior = selections.GetValueOrDefault(register);
                var value = site.Operation switch
                {
                    Operation.Move when source.Mode == AddressingMode.Indexed && site.Size == OperandSize.Word &&
                        bases.TryGetValue(source.Register, out var address) => new Selection((uint)(address + source.Displacement), WordIndex(code, index)),
                    Operation.Move when source.Mode == AddressingMode.DataRegister && site.Size != OperandSize.Byte
                        => selections.GetValueOrDefault(source.Register),
                    Operation.LogicalShiftLeft when source.Mode == AddressingMode.Immediate && prior is { Scale: 1, Tile: 0 }
                        => prior with { Scale = 1 << (int)source.Value },
                    Operation.AddImmediate when prior is { Tile: 0 } => prior with { Tile = (int)source.Value },
                    Operation.Or when source.Mode == AddressingMode.DataRegister && prior != null &&
                        (prior.Flags < 0 || prior.Flags == source.Register) => prior with { Flags = source.Register },
                    Operation.AndImmediate when (source.Value & 0xFFFF) == 0xFFFF => prior,
                    _ => null
                };
                selections.Remove(register);
                if (value != null)
                {
                    selections[register] = value;
                }
                continue;
            }
            if (site is not { Operation: Operation.Move, Size: OperandSize.Word })
            {
                break;
            }
            if (target.Mode == AddressingMode.Indirect && source.Mode == AddressingMode.Immediate)
            {
                record = register;
                size = -1;
                continue;
            }
            if (register != record || target.Mode != AddressingMode.Displacement)
            {
                break;
            }
            if (target.Displacement == 2 && source is { Mode: AddressingMode.Immediate, Value: <= 0xFFF })
            {
                size = (int)source.Value;
                continue;
            }
            if (target.Displacement != 4 || size < 0 || source.Mode != AddressingMode.DataRegister ||
                !selections.TryGetValue(source.Register, out var selection))
            {
                break;
            }
            var columns = 1 + ((size >> 10) & 3);
            var rows = 1 + ((size >> 8) & 3);
            if (selection.Tile == tile && selection.Scale == columns * rows && count % selection.Scale == 0)
            {
                return new SpriteLayout(0, selection.Table, 0, 0, site.Address, tile, count, columns, rows)
                {
                    Flags = Flags(code, start, selection)
                };
            }
            break;
        }
        return null;
    }
}
