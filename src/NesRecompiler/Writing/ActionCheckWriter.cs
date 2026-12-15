using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private List<string> WriteActionChecks(Dictionary<string, string> files, string name, ActionMotion motion,
        EntryStorage storage, ReturnedDecision decision)
    {
        var hooks = new List<string>();
        var rules = new List<ActionChecks>();
        var member = $"Permission_{name}";
        foreach (var check in new ActionCheckRecovery(map).Find(motion, storage, decision))
        {
            var codes = check.Conditions.SelectMany(condition => new[] { condition.Input.Code, condition.Branch.Code }).ToArray();
            if (codes.Distinct().Count() != codes.Length || codes.Any(Operations.ContainsKey))
            {
                continue;
            }
            void Observe(TraceSite site, string statement)
            {
                hooks.Add($$"""
                            console.AfterInstruction(0x{{site.Code.ProgramOffset:X5}}, (frame, pc, offset, ram, state) =>
                            {
                                if (pc == 0x{{site.Pc:X4}} && moving?.Action == ActionKind.{{check.Name}})
                                {
                                    {{statement}}
                                }
                            });
                    """);
            }
            Observe(check.First, "firstCheck = state.Accumulator;");
            Record(name, check.Name + "First", check.First);
            if (check.Second is { } second)
            {
                Observe(second, "secondCheck = state.Accumulator;");
                Record(name, check.Name + "Second", second);
            }
            var tests = new List<CheckTest>();
            foreach (var condition in check.Conditions)
            {
                var number = check.Conditions.Take(tests.Count).Count(item => item.Role == condition.Role) + 1;
                var test = BindActionCheck(name, member, check.Name, condition, number);
                tests.Add(test);
                var target = condition.Branch.TakenPc;
                var outcome = condition.Allows switch
                {
                    true => "None",
                    false => condition.Role
                };
                var otherwise = condition.Branch.Code.Operation switch
                {
                    Operation.BranchIfNotEqual => $"ActionVeto.{condition.Role}",
                    _ => "ActionVeto.Unknown"
                };
                Observe(condition.Branch, $"veto = state.ProgramCounter switch {{ 0x{target:X4} => ActionVeto.{outcome}, _ => {otherwise} }};");
            }
            var first = check.Conditions.Count(condition => condition.Role == "First");
            rules.Add(new ActionChecks(check.Name, tests[0], tests[1], tests.Skip(2).Take(first).ToArray(),
                tests.Skip(first + 2).ToArray()));
        }
        if (rules.Count > 0)
        {
            var source = new ActionCheckSource(name);
            files[$"Rules/{name}/ActionChecks.cs"] = source.Write(rules);
            if (bindings.Any(binding => binding.Name == name && binding.Member == "ActionStep.CenterX"))
            {
                files[$"Rules/{name}/ActionMovement.cs"] = source.WriteMovement(rules);
            }
            files[$"Recompiled/{name}/ActionCheckAdapter.cs"] = $$"""
                public sealed partial class RecompiledProgram
                {
                    private readonly Recovered.{{name}}.ActionChecks {{member}} = new();
                }
                """;
        }
        return hooks;
    }

    private CheckTest BindActionCheck(string name, string member, string action, CheckBranch condition, int index)
    {
        var input = condition.Input.Code;
        var branch = condition.Branch.Code;
        var method = condition.Role switch
        {
            "Skip" => $"SkipChecksOn{action}",
            "Boundary" => $"At{action}Boundary",
            _ => $"Reject{condition.Role}{index}On{action}"
        };
        var arguments = $"0x{branch.Opcode:X2}, 0x{branch.Operand:X2}";
        var limit = input.Operand;
        if (input.Operation == Operation.LoadY)
        {
            limit = 0;
            Operations.Add(input, $"machine.LoadYForBranch({Read(input)});");
            Operations.Add(branch, $"machine.BranchOnLoad({arguments}, {member}.{method});");
        }
        else
        {
            var compare = input.Operation switch
            {
                Operation.CompareX => "CompareXForBranch",
                Operation.CompareY => "CompareYForBranch",
                _ => "CompareForBranch"
            };
            var predicate = branch.Operation switch
            {
                Operation.BranchIfNotEqual => $"!{member}.{method}(value)",
                _ => $"{member}.{method}(value)"
            };
            Operations.Add(input, $"machine.{compare}(machine.Immediate(0x{input.Opcode:X2}, 0x{input.Operand:X2}));");
            Operations.Add(branch, $"machine.BranchOnComparison({arguments}, (value, _) => {predicate});");
        }
        bindings.Add((name, $"ActionChecks.{method}", branch));
        Record(name, method, condition.Branch);
        var relation = branch.Operation switch
        {
            Operation.BranchIfNotEqual => UnsignedRelation.Equal,
            _ => Relation(branch)
        };
        return new CheckTest(method, relation, limit);
    }
}
