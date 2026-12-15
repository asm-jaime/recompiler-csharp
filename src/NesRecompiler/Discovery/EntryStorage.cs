using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record EntryStorage(TraceSite Index, TraceSite RestoreX, TraceSite RestoreY, TraceSite SaveX, TraceSite SaveY);

internal sealed class EntryRecovery
{
    public EntryStorage? Find(ExecutionMap map, ReturnedDecision decision)
    {
        var blocks = map.Sites.Where(site => site.Code is { Operation: LoadX, Mode: AddressMode.ZeroPage })
            .Select(site => site.Block().Take(5).ToArray()).Where(block => block.Length == 5).ToList();
        var x = decision.X.Argument.Code.Operand;
        var y = decision.Y.Argument.Code.Operand;
        var matches = new List<EntryStorage>();
        foreach (var load in blocks)
        {
            if (!Indexed(load[1], LoadAccumulator) || !Direct(load[2], StoreAccumulatorZeroPage, x) ||
                !Indexed(load[3], LoadAccumulator) || !Direct(load[4], StoreAccumulatorZeroPage, y))
            {
                continue;
            }
            foreach (var save in blocks)
            {
                if (save[0].Code.Operand == load[0].Code.Operand &&
                    Direct(save[1], LoadAccumulator, x) && Indexed(save[2], StoreAccumulator) &&
                    Direct(save[3], LoadAccumulator, y) && Indexed(save[4], StoreAccumulator) &&
                    load[1].Code.Operand == save[2].Code.Operand && load[3].Code.Operand == save[4].Code.Operand &&
                    decision.Dispatch.Returns.All(sample => save[0].Examples.ContainsKey(sample.Page[save[0].Code.Operand])))
                {
                    matches.Add(new EntryStorage(load[0], load[1], load[3], save[2], save[4]));
                }
            }
        }
        return matches switch { [var only] => only, _ => null };
    }

    private bool Indexed(TraceSite site, Operation operation) =>
        site.Code.Operation == operation && site.Code.Mode == AddressMode.AbsoluteX && site.Code.Operand <= 0x700;

    private bool Direct(TraceSite site, Operation operation, int operand) =>
        site.Code.Operation == operation && site.Code.Mode == AddressMode.ZeroPage && site.Code.Operand == operand;
}
