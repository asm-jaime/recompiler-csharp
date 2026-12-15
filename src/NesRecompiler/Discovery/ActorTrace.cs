using NesRecompiler.Decoding;
using NesRecompiler.Runtime;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal readonly record struct IndexedValue(TraceSite Load, byte Index, byte Value, int Frame, TraceSite? Scratch = null)
{
    public int Base => Load.Code.Operand;
    public TraceSite? Copy { get; init; }
}

internal sealed record Drawing(int Frame, int Slot, IndexedValue X, IndexedValue Y, byte ScreenX, byte ScreenY);
internal sealed record ActorStorage(TraceSite Selector, TraceSite SaveX, TraceSite SaveY, IndexedValue X, IndexedValue Y,
    List<Drawing> Drawings, int[] Indices)
{
    public List<Movement> Movements { get; } = [];
}

internal sealed class ActorTrace
{
    private readonly IndexedValue?[] memory = new IndexedValue?[2048];
    private IndexedValue? accumulator;
    private IndexedValue? x;
    private IndexedValue? y;
    private IndexedValue? operand;
    private readonly Dictionary<TraceSite, Dictionary<int, IndexedValue>> saves = [];
    private readonly HashSet<TraceSite> ambiguous = [];
    private readonly List<Drawing> drawings = [];
    private (int Address, IndexedValue? Origin, byte Value) spriteY;

    public void Interrupt()
    {
        accumulator = x = y = operand = null;
    }

    public void Finish(Instruction instruction)
    {
        switch (instruction.Operation)
        {
            case LoadAccumulator or LoadAccumulatorAbsolute or LoadAccumulatorImmediate:
                accumulator = operand;
                break;
            case LoadX or LoadXImmediate:
                x = operand;
                break;
            case LoadY:
                y = operand;
                break;
            case TransferAccumulatorToX:
                x = accumulator;
                break;
            case TransferAccumulatorToY:
                y = accumulator;
                break;
            case TransferXToAccumulator:
                accumulator = x;
                break;
            case TransferYToAccumulator:
                accumulator = y;
                break;
            case TransferStackPointerToX or IncrementX or DecrementX:
                x = null;
                break;
            case IncrementY or DecrementY:
                y = null;
                break;
            case AddWithCarry or SubtractWithCarry when instruction.Mode != AddressMode.Immediate:
                accumulator = operand;
                break;
            case ShiftLeft or ShiftRight or RotateLeft or RotateRight when instruction.Mode == AddressMode.Accumulator:
            case And or Or or ExclusiveOr or PullAccumulator:
                accumulator = null;
                break;
        }
        operand = null;
    }

    public void Access(TraceSite? site, RamAccess access)
    {
        int address = access.Address;
        if (site == null)
        {
            memory[address] = null;
            return;
        }
        var code = site.Code;
        if (access.Bus.Kind == BusAccessKind.Read)
        {
            operand = code.Mode switch
            {
                AddressMode.AbsoluteX or AddressMode.ZeroPageX when address == code.Operand + access.Registers.X =>
                    new IndexedValue(site, access.Registers.X, access.Bus.Value, access.Frame),
                AddressMode.Absolute or AddressMode.ZeroPage => memory[address],
                _ => null
            };
            return;
        }
        var source = code.Operation switch
        {
            StoreAccumulator or StoreAccumulatorAbsolute or StoreAccumulatorZeroPage => accumulator,
            StoreX => x,
            StoreY => y,
            Increment or Decrement => memory[address],
            _ => null
        };
        if (code.Operation == StoreAccumulatorZeroPage && source is { } value)
        {
            source = value with { Scratch = site };
        }
        if (source is { } originValue && code is { Operation: StoreAccumulator, Mode: AddressMode.AbsoluteX or AddressMode.AbsoluteY })
        {
            source = originValue with { Copy = site };
        }
        memory[address] = source;
        if (code is not { Operation: StoreAccumulator, Mode: AddressMode.ZeroPageX or AddressMode.AbsoluteX })
        {
            return;
        }
        if (source is not { Scratch: not null } origin || origin.Frame != access.Frame ||
            origin.Base != code.Operand || origin.Index != access.Registers.X || origin.Base + origin.Index != address)
        {
            ambiguous.Add(site);
            return;
        }
        if (!saves.TryGetValue(site, out var indices))
        {
            indices = [];
            saves.Add(site, indices);
        }
        if (indices.Values.FirstOrDefault() is { Load: not null } prior &&
            (prior.Load != origin.Load || prior.Scratch != origin.Scratch))
        {
            ambiguous.Add(site);
        }
        indices[origin.Index] = origin;
    }

    public void Upload(int frame, int destination, int address, byte value)
    {
        if (destination % 4 == 0)
        {
            spriteY = (address, memory[address], value);
        }
        if (destination % 4 == 3 && address == spriteY.Address + 3 && memory[address] is { } horizontal &&
            spriteY.Origin is { } vertical && horizontal.Frame == vertical.Frame && frame - horizontal.Frame <= 1 &&
            horizontal.Index == vertical.Index && horizontal.Base != vertical.Base && drawings.Count < 65536)
        {
            drawings.Add(new Drawing(frame, destination / 4, horizontal, vertical, value, spriteY.Value));
        }
    }

    public IEnumerable<ActorStorage> Find(ExecutionMap map)
    {
        foreach (var selector in map.Sites.Where(site => site.Code is { Operation: LoadX, Mode: AddressMode.ZeroPage }))
        {
            if (selector.Block().Take(5).ToArray() is not [_, var readX, var saveX, var readY, var saveY] ||
                !Matches(readX, saveX) || !Matches(readY, saveY))
            {
                continue;
            }
            var indices = saves[saveX].Keys.Order().ToArray();
            if (indices.Length < 2 || !indices.SequenceEqual(saves[saveY].Keys.Order()) ||
                Math.Abs(saveX.Code.Operand - saveY.Code.Operand) <= indices[^1])
            {
                continue;
            }
            var copies = drawings.Where(copy => copy.X.Base == saveX.Code.Operand && copy.Y.Base == saveY.Code.Operand &&
                saves[saveX].ContainsKey(copy.X.Index)).ToList();
            if (copies.Select(copy => copy.X.Index).Distinct().Count() >= 2)
            {
                yield return new ActorStorage(selector, saveX, saveY, saves[saveX][indices[0]], saves[saveY][indices[0]], copies, indices);
            }
        }
    }

    private bool Matches(TraceSite read, TraceSite save) =>
        !ambiguous.Contains(save) && saves.TryGetValue(save, out var values) &&
        read.Code is { Operation: LoadAccumulator, Mode: AddressMode.ZeroPage } &&
        read.Code.Operand == values.First().Value.Scratch!.Code.Operand &&
        save.Predecessors.Count == 1;
}
