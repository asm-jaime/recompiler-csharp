using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private readonly List<string> movements =
        ["Decision\tFrame\tIndex\tX\tY\tProposedX\tProposedY\tOutcome\tChecksHex\tP1Hex\tBranches\tDisplacementX\tDisplacementY"];

    private void WriteMovement(ActorStorage storage, string actor, string name)
    {
        var steps = storage.Movements;
        var loads = steps.SelectMany(step => step.Tests).Select(test => test.Load).Distinct().ToList();
        var checks = loads.Select((site, index) => (site, index)).ToDictionary(pair => pair.site, pair => $"check{pair.index + 1}");
        foreach (var (load, check) in checks)
        {
            Record(name, check, load);
        }
        foreach (var test in steps.SelectMany(step => step.Tests).DistinctBy(test => test.Branch))
        {
            Record(name, checks[test.Load] + "Branch", test.Branch);
        }
        foreach (var step in steps)
        {
            var values = step.Tests.DistinctBy(test => test.Load).Select(test => $"{test.Value:X2}");
            var path = step.Tests.Select(test => $"{test.Branch.Id}={test.Taken}");
            if (step.Unsupported)
            {
                path = path.Append("unsupported");
            }
            movements.Add($"{name}\t{step.Frame}\t{step.Index}\t{step.X}\t{step.Y}\t{step.ProposedX}\t{step.ProposedY}\t" +
                $"{step.Outcome}\t{string.Join(",", values)}\t{step.Buttons:X2}\t{string.Join(",", path)}\t{step.DisplacementX}\t{step.DisplacementY}");
        }
        var parameters = string.Join(", ", checks.Values.Select(check => $"byte {check}"));
        var body = ExplainPath(steps, checks, 0, "        ");
        methods.Add($$"""
                public bool? Observed{{name}}({{parameters}})
                {
            {{body}}
                }
            """);
        foreach (var example in steps.DistinctBy(step => step.Outcome))
        {
            summary.Add($"  Frame {example.Frame}, {actor} slot {example.Index} at ({example.X}, {example.Y}) proposed " +
                $"({example.ProposedX}, {example.ProposedY}). Result {example.Outcome}. See movement.tsv.");
        }
    }

    private string ExplainPath(List<Movement> steps, Dictionary<TraceSite, string> checks, int depth, string indent)
    {
        if (steps.Count == 0 || (depth == 0 && steps.Any(step => step.Unsupported && step.Tests.Count == 0)))
        {
            return indent + "return null;";
        }
        if (steps.All(step => step.Tests.Count == depth))
        {
            var result = steps.Select(step => step.Outcome).Distinct().ToArray() switch
            {
                ["Committed"] => "true",
                ["SkippedPair"] => "false",
                _ => "null"
            };
            return indent + $"return {result};";
        }
        if (steps.Any(step => step.Tests.Count <= depth) ||
            steps.Select(step => step.Tests[depth].Branch).Distinct().ToArray() is not [_])
        {
            return indent + "return null;";
        }
        var test = steps[0].Tests[depth];
        var taken = steps.Where(step => step.Tests[depth].Taken).ToList();
        var other = steps.Where(step => !step.Tests[depth].Taken).ToList();
        return $$"""
            {{indent}}if ({{checks[test.Load]}} {{test.Condition}})
            {{indent}}{
            {{ExplainPath(taken, checks, depth + 1, indent + "    ")}}
            {{indent}}}
            {{ExplainPath(other, checks, depth + 1, indent)}}
            """;
    }
}
