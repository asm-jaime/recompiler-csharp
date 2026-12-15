using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

internal sealed class RuleCoverage(string path)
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
            output.WriteLine($"NES\tDendy\t{DendyConsole.CyclesPerFrame}\t{visit.Pc:X4}\t{visit.Offset:X5}\t{visit.Rule}\t{visit.Execution}\t{count}");
        }
    }
}
