using NesRecompiler.Decoding;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record DrawingHelper(TraceSite Load, TraceSite Call, TraceSite Return, TraceSite StoreY,
    TraceSite StoreX, TraceSite Complete);

internal sealed class DrawingHelperRecovery
{
    public IEnumerable<DrawingHelper> Find(ActorStorage storage)
    {
        var sources = storage.Drawings.DistinctBy(draw => (draw.X.Load, draw.Y.Load, draw.X.Copy, draw.Y.Copy));
        foreach (var draw in sources)
        {
            var load = draw.X.Load;
            if (draw.Y.Load.Code.Operation != LoadY || draw.Y.Load.Next != load ||
                load.Code.Operation != LoadAccumulator || load.Next?.Code.Operation != TransferAccumulatorToX ||
                load.Block().Last() is not { Code.Operation: JumpToSubroutine } call ||
                call.Continuations.ToArray() is not [var continuation] ||
                draw.X.Copy is not { Code.Mode: AddressMode.AbsoluteX, Next: { } complete } storeX ||
                draw.Y.Copy is not { Code.Mode: AddressMode.AbsoluteX } storeY ||
                storeY.Code.Operand % 256 != 0 || storeY.Code.Operand >= 2048 ||
                storeX.Code.Operand != storeY.Code.Operand + 3 ||
                !storeY.Block().Contains(storeX))
            {
                continue;
            }
            yield return new DrawingHelper(load, call, continuation, storeY, storeX, complete);
        }
    }
}
