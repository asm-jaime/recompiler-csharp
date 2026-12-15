using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private string InputResponse(ActorStorage storage, string key, string actor)
    {
        var probes = new List<(string Button, int Frame, int Slot)>();
        foreach (var button in new[] { "Right", "Left", "Up", "Down" })
        {
            var axis = button switch { "Right" or "Left" => storage.X.Base, _ => storage.Y.Base };
            var first = map.Responses.Where(response => response.Button == button && response.First > 0 &&
                storage.Indices.Contains(response.Address - axis)).GroupBy(response => response.First).OrderBy(group => group.Key).FirstOrDefault();
            if (first == null)
            {
                continue;
            }
            foreach (var response in first)
            {
                probes.Add((button, response.First, response.Address - axis));
            }
        }
        foreach (var probe in probes.OrderBy(probe => probe.Frame))
        {
            summary.Add($"  P1 {probe.Button} held from frame {map.ProbeStart} first changed the matching axis of {actor} slot {probe.Slot} " +
                $"at frame {probe.Frame} among these slots. See input.tsv.");
        }
        if (probes.Count > 0)
        {
            var evidence = probes.OrderBy(probe => probe.Frame).Select(probe =>
                $"        new(StepDirection.{probe.Button}, {map.ProbeStart}, {probe.Frame}, {probe.Slot}),");
            methods.Add($$"""
                    public P1Probe[] ProbesFor{{actor}}() =>
                    [
                {{string.Join("\n", evidence)}}
                    ];
                """);
        }
        var earliest = probes.GroupBy(probe => probe.Frame).OrderBy(group => group.Key).FirstOrDefault();
        if (earliest?.Select(probe => probe.Slot).Distinct().ToArray() is not [var slot])
        {
            return "";
        }
        var property = Symbol(key + ".RespondedFirstToP1", "RespondedFirstToP1");
        summary.Add($"  {property} marks the earliest slot across these probes. Ownership is unconfirmed.");
        return $"    public bool {property} => Index == {slot};";
    }

    private string Heading(ActorStorage storage, string key, string actor)
    {
        if (new DirectionRecovery().Find(storage) is not { } table)
        {
            return "";
        }
        var property = Symbol(key + ".Heading", "Heading");
        Record(actor, property, table.Field);
        Record(actor, "HorizontalDelta", table.Horizontal);
        Record(actor, "VerticalDelta", table.Vertical);
        var directions = table.Directions.OrderBy(pair => pair.Key)
            .Select(pair => $"        {pair.Key} => StepDirection.{pair.Value},");
        summary.Add($"  {actor}.{property} decodes the shared index into two delta tables at this hook. " +
            "Directions use observed unit proposals, including skipped steps.");
        return $$"""
                public StepDirection {{property}} => (ram[0x{{table.Field.Code.Operand:X4}} + index] & 0x{{table.Mask:X2}}) switch
                {
            {{string.Join("\n", directions)}}
                    _ => StepDirection.Unknown
                };
            """;
    }

    private void WriteExamples(ActorStorage storage, string name)
    {
        var examples = storage.Movements.Where(step => step.Outcome != "Unknown")
            .DistinctBy(step => (step.Index, step.Outcome, step.Request, step.Direction))
            .OrderBy(step => step.Index).ThenBy(step => step.Frame).Take(12);
        var lines = new List<string>();
        foreach (var step in examples)
        {
            var committed = step.Outcome switch { "Committed" => "true", _ => "false" };
            var values = step.Tests.DistinctBy(test => test.Load).Select(test => test.Value);
            lines.Add($"        new(Frame: {step.Frame}, Slot: {step.Index}, StepDirection.{step.Request}, StepDirection.{step.Direction},");
            lines.Add($"            X: {step.X}, Y: {step.Y}, ProposedX: {step.ProposedX}, ProposedY: {step.ProposedY},");
            lines.Add($"            DisplacementX: {step.DisplacementX}, DisplacementY: {step.DisplacementY}, " +
                $"Checks: [{string.Join(", ", values)}], Committed: {committed}),");
        }
        methods.Add($$"""
                public StepExample[] ExamplesFor{{name}}() =>
                [
            {{string.Join("\n", lines)}}
                ];
            """);
    }
}
