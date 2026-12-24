using Ps1Recompiler.Discovery;

namespace Ps1Recompiler;

public sealed class DataResolver
{
    public ProgramData Resolve(IEnumerable<DataFinding> findings)
    {
        var all = findings.ToArray();
        return new ProgramData(
            all.OfType<FieldGroup>().OrderBy(group => group.Fields[0].Address).ToArray(),
            all.OfType<LooseField>().Select(loose => loose.Field).OrderBy(field => field.Address).ToArray(),
            all.OfType<IndexedTable>().OrderBy(table => table.Address).ThenBy(table => table.Stride).ToArray(),
            all.OfType<AmountUpdate>().Select(amount => amount.Update).OrderBy(update => update.Change.Address).ToArray());
    }
}
