using NesRecompiler.Decoding;
using NesRecompiler.Discovery;
using Recompiler.Core;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteIndexedStep(Dictionary<string, string> files, IndexedDecision decision, string name)
    {
        if (map.Cartridge.HasBankedProgram || decision.Update.Predecessors is not [var add] ||
            !Independent(decision))
        {
            summary.Add($"{name} uses timed fallback because the mapping or field independence is unresolved.");
            return;
        }

        var branch = decision.Branch.Code;
        var model = new IndexedStep(name, decision.Last, Relation(branch), (byte)decision.Taken.Code.Operand,
            (byte)decision.Other.Code.Operand);
        var member = $"Rule_{name}";
        files[$"Rules/{name}/IndexedStep.cs"] = new IndexedStepSource(model).Write();
        files[$"Recompiled/{name}/StepAdapter.cs"] = $$"""
            public sealed partial class RecompiledProgram
            {
                private readonly Recovered.{{name}}.IndexedStep {{member}} = new();
            }
            """;
        Operations.Add(decision.Compare.Code, $"machine.CompareForBranch({Read(decision.Compare.Code)});");
        Operations.Add(branch, $"machine.BranchOnComparison(0x{branch.Opcode:X2}, 0x{branch.Operand:X2}, {member}.Choose);");
        Operations.Add(decision.Taken.Code, $"machine.LoadAccumulatorImmediate(0x{model.WhenTrue:X2}, {member}.WhenTrue);");
        Operations.Add(decision.Other.Code, $"machine.LoadAccumulatorImmediate(0x{model.WhenFalse:X2}, {member}.WhenFalse);");
        Operations.Add(add.Code, $"machine.Advance({Read(add.Code)}, {member}.Advance);");
        Record(name, "Advance", add);
        bindings.Add((name, "IndexedStep.Choose", branch));
        bindings.Add((name, "IndexedStep.WhenTrue", decision.Taken.Code));
        bindings.Add((name, "IndexedStep.WhenFalse", decision.Other.Code));
        bindings.Add((name, "IndexedStep.Advance", add.Code));
        summary.Add($"Rules/{name}/IndexedStep.cs contains the executable choice and wrapped update.");
        summary.Add("Run uses ordinary values. The timed loop calls Choose and Advance one instruction at a time.");
        summary.Add("Direct entry at a branch without its comparison uses live flags. An incoming carry uses the CPU addition.");
    }

    private UnsignedRelation Relation(Instruction branch) => branch.Operation switch
    {
        Operation.BranchIfCarryClear => UnsignedRelation.Below,
        Operation.BranchIfCarrySet => UnsignedRelation.AtLeast,
        Operation.BranchIfEqual => UnsignedRelation.Equal,
        Operation.BranchIfNotEqual => UnsignedRelation.Different,
        _ => throw new InvalidOperationException()
    };

    private string Read(Instruction code) =>
        $"machine.ReadOperand(machine.{code.Mode}(0x{code.Opcode:X2}, 0x{code.Operand:X4}))";

    private bool Independent(IndexedDecision decision)
    {
        var fields = new HashSet<int> { decision.Target };
        for (var index = 0; index <= decision.Last; index++)
        {
            if (!fields.Add(decision.Value + index) || !fields.Add(decision.Step + index) ||
                !fields.Add(decision.Buffer + 4 * index))
            {
                return false;
            }
        }
        return true;
    }
}
