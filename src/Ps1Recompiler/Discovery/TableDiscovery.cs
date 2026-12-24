using Recompiler.Core;

namespace Ps1Recompiler.Discovery;

public sealed class TableDiscovery : IAnalysisPass<ProgramMap, DataFinding>
{
    public IEnumerable<DataFinding> Discover(ProgramMap program)
    {
        return new MemorySites().Read(program).Where(site => site.Stride > 0).GroupBy(site => (site.Address, site.Stride))
            .Select(group => new IndexedTable(group.Key.Address, group.Key.Stride, group.Max(site => site.Width), group.Any(site => site.Write),
                group.Select(site => site.Function).Distinct().Order().ToArray()));
    }
}
