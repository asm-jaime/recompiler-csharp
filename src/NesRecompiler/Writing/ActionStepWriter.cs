using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteActionSteps(Dictionary<string, string> files, string name, OffsetStep[] steps, ActionAlignment? alignment)
    {
        var sites = steps.SelectMany(step => new[] { (step.Compare ?? step.Change).Code, step.Branch.Code }).ToArray();
        if (sites.Distinct().Count() != sites.Length || sites.Any(Operations.ContainsKey))
        {
            return;
        }
        var member = $"Step_{name}";
        var rules = steps.Select(step => new AxisStep(step.Name, step.Compare != null,
            step.Compare?.Code.Operand ?? 128, step.Reset.Code.Operand));
        var source = new ActionStepSource(name);
        if (alignment != null && !Operations.ContainsKey(alignment.X.Code) && !Operations.ContainsKey(alignment.Y.Code))
        {
            foreach (var (axis, center) in new[] { ("CenterX", alignment.X), ("CenterY", alignment.Y) })
            {
                var code = center.Code;
                Operations.Add(code, $"machine.CompareAccumulator(machine.Immediate(0x{code.Opcode:X2}, 0x{code.Operand:X2}, {member}.{axis}));");
                bindings.Add((name, $"ActionStep.{axis}", code));
                Record(name, axis, center);
            }
            files[$"Rules/{name}/ActionStep.cs"] = source.WriteAligned(rules, alignment.X.Code.Operand, alignment.Y.Code.Operand);
        }
        else
        {
            files[$"Rules/{name}/ActionStep.cs"] = source.Write(rules);
        }
        files[$"Recompiled/{name}/ActionStepAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{name}}.ActionStep {{member}} = new();
            }
            """;
        foreach (var step in steps)
        {
            var branch = step.Branch.Code;
            var method = $"StayOn{step.Name}";
            var arguments = $"0x{branch.Opcode:X2}, 0x{branch.Operand:X2}";
            if (step.Compare is { Code: var compare })
            {
                Operations.Add(compare, $"machine.CompareForBranch(machine.Immediate(0x{compare.Opcode:X2}, 0x{compare.Operand:X2}));");
                Operations.Add(branch, $"machine.BranchOnComparison({arguments}, (value, _) => {member}.{method}(value));");
            }
            else
            {
                var change = step.Change.Code;
                Operations.Add(change, $"machine.DecrementForBranch(machine.ZeroPage(0x{change.Opcode:X2}, 0x{change.Operand:X2}));");
                Operations.Add(branch, $"machine.BranchOnLoad({arguments}, {member}.{method});");
            }
            bindings.Add((name, $"ActionStep.{method}", branch));
            Record(name, step.Name + "Offset", step.Change);
            Record(name, method, step.Branch);
            Record(name, step.Name + "Reset", step.Reset);
        }
    }
}
