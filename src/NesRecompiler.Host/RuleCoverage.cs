using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

internal sealed class RuleCoverage(string path, DendyConsole console)
{
    private readonly Dictionary<RuleVisit, long> visits = [];

    public void Observe(RuleVisit visit)
    {
        visits[visit] = visits.GetValueOrDefault(visit) + 1;
    }

    public void Write()
    {
        using var output = File.CreateText(path);
        output.WriteLine("Console\tRegion\tCyclesPerFrame\tCPU\tPRG\tRule\tExecution\tVisits");
        foreach (var (visit, count) in visits.OrderBy(item => item.Key.Offset).ThenBy(item => item.Key.Pc)
            .ThenBy(item => item.Key.Execution, StringComparer.Ordinal))
        {
            var offset = visit.Offset switch
            {
                < 0 => "",
                _ => visit.Offset.ToString("X5")
            };
            output.WriteLine(FormattableString.Invariant($"NES\t{console.RegionName}\t{console.NominalCyclesPerFrame}\t{visit.Pc:X4}\t{offset}\t{visit.Rule}\t{visit.Execution}\t{count}"));
        }
    }
}
