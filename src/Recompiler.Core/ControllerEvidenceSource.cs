namespace Recompiler.Core;

public sealed record ControllerProbe(string Button, int HeldFrom, int FirstChange, int Slot);

public sealed class ControllerEvidenceSource
{
    public string Write(string actor, IEnumerable<ControllerProbe> probes)
    {
        var examples = probes.Distinct().OrderBy(probe => probe.FirstChange).ThenBy(probe => probe.Slot)
            .ThenBy(probe => probe.Button, StringComparer.Ordinal)
            .Select(probe => $"        new(Button.{probe.Button}, {probe.HeldFrom}, {probe.FirstChange}, {probe.Slot}),");
        return $$"""
            namespace Recovered.{{actor}};

            public enum Button { Up, Down, Left, Right }
            public enum Response { Unknown, Earliest, Tied, Later }
            public readonly record struct Probe(Button Button, int HeldFrom, int FirstChange, int Slot);

            public sealed class ControllerEvidence
            {
                private readonly Probe[] probes =
                [
            {{string.Join("\n", examples)}}
                ];

                public System.ReadOnlySpan<Probe> Probes => probes;

                public Response ForSlot(int slot, Button? button = null)
                {
                    var slotFirst = int.MaxValue;
                    var otherFirst = int.MaxValue;
                    foreach (var probe in probes)
                    {
                        if (button.HasValue && probe.Button != button.Value)
                        {
                            continue;
                        }
                        if (probe.Slot == slot)
                        {
                            slotFirst = System.Math.Min(slotFirst, probe.FirstChange);
                        }
                        else
                        {
                            otherFirst = System.Math.Min(otherFirst, probe.FirstChange);
                        }
                    }
                    if (slotFirst == int.MaxValue)
                    {
                        return Response.Unknown;
                    }
                    if (slotFirst > otherFirst)
                    {
                        return Response.Later;
                    }
                    if (otherFirst == slotFirst)
                    {
                        return Response.Tied;
                    }
                    return Response.Earliest;
                }
            }
            """;
    }
}
