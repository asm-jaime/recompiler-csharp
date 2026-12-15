using Recompiler.Core;
using static NesRecompiler.Decoding.Operation;

namespace NesRecompiler.Discovery;

internal sealed record CellRequest(Direction Direction, TraceSite Mask);
internal sealed record CellSelection(TraceSite Select, CellRequest[] Requests);

internal sealed class CellSelectionRecovery
{
    public CellSelection? Find(CellActor actor)
    {
        var requests = new List<CellRequest>();
        TraceSite? select = null;
        ushort next = 0;
        foreach (var step in actor.Steps.OrderBy(step => step.Call.Pc))
        {
            if (step.Call.Predecessors is not [var branch] || branch.Predecessors is not [var mask] ||
                mask.Predecessors is not [var transfer] || transfer.Next != mask || mask.Next != branch ||
                branch.Next != step.Call || requests.Any(request => request.Mask.Code.Operand == mask.Code.Operand))
            {
                return null;
            }
            if (select == null)
            {
                if (transfer.Code.Operation != TransferAccumulatorToX)
                {
                    return null;
                }
                select = transfer;
            }
            else if (transfer.Pc != next || transfer.Code.Operation != TransferXToAccumulator)
            {
                return null;
            }
            requests.Add(new CellRequest(step.Direction, mask));
            next = step.Call.NextPc;
        }
        return select switch
        {
            null => null,
            _ => new CellSelection(select, requests.ToArray())
        };
    }
}
