using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteChanges(Dictionary<string, string> files)
    {
        foreach (var check in new ChangeRecovery().Discover(map))
        {
            var compare = check.Current.Code;
            var branch = check.Skip.Code;
            if (Operations.ContainsKey(compare) || Operations.ContainsKey(branch))
            {
                continue;
            }
            var key = $"Change_{check.Skip.Id}";
            var name = Symbol(key, key);
            var member = $"Rule_{check.Skip.Id}";
            files[$"Rules/{name}/Change.cs"] = $$"""
                namespace Recovered.{{name}};

                public sealed partial class Change
                {
                    public bool ShouldApply(byte requested, byte current)
                    {
                        var apply = requested != current;
                        Adjust(requested, current, ref apply);
                        return apply;
                    }

                    partial void Adjust(byte requested, byte current, ref bool apply);
                }
                """;
            files[$"Recompiled/{name}/ChangeAdapter.cs"] = $$"""
                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.Change {{member}} = new();
                }
                """;
            Operations.Add(compare, $"machine.CompareForBranch({Read(compare)});");
            Operations.Add(branch, $"machine.BranchOnComparison(0xF0, 0x{branch.Operand:X2}, (requested, current) => !{member}.ShouldApply(requested, current));");
            bindings.Add((name, "Change.ShouldApply", branch));
            Record(name, "Request", check.Request);
            Record(name, "Current", check.Current);
            Record(name, "Skip", check.Skip);
            Record(name, "Call", check.Call);
            Record(name, "Reload", check.Reload);
            Record(name, "Commit", check.Commit);
        }
    }
}
