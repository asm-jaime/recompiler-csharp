using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteChecks(Dictionary<string, string> files, ActorStorage storage, string actor)
    {
        if (map.Cartridge.UsesMmc3 || new StepCheckRecovery().Find(storage) is not { } checks ||
            Operations.ContainsKey(checks.First.Low.Code) || Operations.ContainsKey(checks.Second.Low.Code))
        {
            return;
        }
        var thresholds = new StepChecksSource(actor, checks.First.Compare.Code.Operand, checks.Second.Compare.Code.Operand);
        files[$"Rules/{actor}/StepChecks.cs"] = thresholds.Write();
        var member = $"Checks_{actor}";
        files[$"Recompiled/{actor}/CheckAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{actor}}.StepChecks {{member}} = new();
            }
            """;
        foreach (var (label, check) in new[] { ("First", checks.First), ("Second", checks.Second) })
        {
            var branch = check.Low.Code;
            bindings.Add((actor, $"StepChecks.Below{label}Minimum", branch));
            var compare = check.Compare.Code;
            Operations.Add(compare, $"machine.CompareForBranch(machine.Immediate(0x{compare.Opcode:X2}, 0x{compare.Operand:X2}));");
            Operations.Add(branch, $"machine.BranchOnComparison(0x{branch.Opcode:X2}, 0x{branch.Operand:X2}, (value, _) => {member}.Below{label}Minimum(value));");
            Record(actor, label + "Read", check.Read);
            Record(actor, label + "High", check.High);
            Record(actor, label + "Zero", check.Zero);
            Record(actor, label + "Minimum", check.Compare);
            Record(actor, label + "BelowMinimum", check.Low);
        }
        summary.Add($"Rules/{actor}/StepChecks.cs evaluates the two ordered vetoes for the paired stores.");
        summary.Add("Check takes the first byte and a function that supplies the second only if needed.");
        summary.Add("The timed game reads the values and calls the two minimum tests on the nonzero, low-half paths.");
        summary.Add("Address calculations, helper calls and effects after a veto remain in Recompiled/.");
        WriteTurn(files, storage, actor, checks.First, checks.Second);
    }
}
