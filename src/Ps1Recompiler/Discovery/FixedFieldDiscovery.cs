using Recompiler.Core;

namespace Ps1Recompiler.Discovery;

public sealed class FixedFieldDiscovery : IAnalysisPass<ProgramMap, DataFinding>
{
    private const int MaximumGap = 8;

    public IEnumerable<DataFinding> Discover(ProgramMap program)
    {
        var fields = new MemorySites().Read(program).Where(site => site.Stride == 0).GroupBy(site => site.Address)
            .Select(group => new StorageField(group.Key, group.Max(site => site.Width), group.Select(site => site.Function).Distinct().Order().ToArray(),
                group.Any(site => !site.Write), group.Any(site => site.Write))).ToArray();
        var grouped = new HashSet<uint>();
        foreach (var group in new FieldGrouping(MaximumGap).Group(fields))
        {
            grouped.UnionWith(group.Select(field => field.Address));
            yield return new FieldGroup(group);
        }

        foreach (var field in fields.Where(field => !grouped.Contains(field.Address)))
        {
            yield return new LooseField(field);
        }
    }
}
