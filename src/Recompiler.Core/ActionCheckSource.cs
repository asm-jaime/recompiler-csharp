namespace Recompiler.Core;

public sealed record CheckTest(string Method, UnsignedRelation Relation, int Limit);
public sealed record ActionChecks(string Name, CheckTest Skip, CheckTest Boundary, CheckTest[] First, CheckTest[] Second);

public sealed class ActionCheckSource(string name)
{
    public string WriteMovement(IEnumerable<ActionChecks> checks) => $$"""
        namespace Recovered.{{name}};

        public readonly record struct ActionAttempt(ActionPosition Proposal, ActionVeto Veto, ActionPosition? Result);

        public sealed class ActionMovement
        {
            private readonly ActionStep step = new();
            private readonly ActionChecks checks = new();

            public ActionAttempt Evaluate(ActionPosition before, ActionKind request,
                System.Func<byte> readFirst, System.Func<byte> readSecond)
            {
                var proposal = step.Update(before, request);
                var veto = request switch
                {
        {{string.Join("\n", checks.Select(Dispatch))}}
                    _ => ActionVeto.Unknown
                };
                ActionPosition? result = veto switch
                {
                    ActionVeto.None => proposal,
                    ActionVeto.Unknown => null,
                    _ => before
                };
                return new ActionAttempt(proposal, veto, result);
            }
        }
        """;

    private string Dispatch(ActionChecks check)
    {
        var axis = check.Name.Last();
        var offset = axis switch { 'X' => "before.OffsetX", _ => "before.OffsetY!.Value" };
        var reads = check.Second.Length switch { 0 => "readFirst", _ => "readFirst, readSecond" };
        return $"            ActionKind.{check.Name} => checks.Check{check.Name}(before.Cell.{axis}, {offset}, {reads}),";
    }

    public string Write(IEnumerable<ActionChecks> checks) => $$"""
        namespace Recovered.{{name}};

        public sealed class ActionChecks
        {
        {{string.Join("\n\n", checks.Select(Method))}}
        }
        """;

    private string Method(ActionChecks check)
    {
        var parameters = "byte cell, byte offset, System.Func<byte> readFirst";
        var second = "";
        if (check.Second.Length > 0)
        {
            parameters += ", System.Func<byte> readSecond";
            second = Read("Second", check.Second) + "\n";
        }
        var tests = new[] { check.Skip, check.Boundary }.Concat(check.First).Concat(check.Second);
        return $$"""
                public ActionVeto Check{{check.Name}}({{parameters}})
                {
                    if ({{check.Skip.Method}}(offset))
                    {
                        return ActionVeto.None;
                    }
                    if ({{check.Boundary.Method}}(cell))
                    {
                        return ActionVeto.Boundary;
                    }
            {{Read("First", check.First)}}
            {{second}}        return ActionVeto.None;
                }

            {{string.Join("\n", tests.Select(Predicate))}}
            """;
    }

    private string Read(string field, CheckTest[] tests)
    {
        var variable = field.ToLowerInvariant();
        var reject = string.Join(" || ", tests.Select(test => $"{test.Method}({variable})"));
        return $$"""
                    var {{variable}} = read{{field}}();
                    if ({{reject}})
                    {
                        return ActionVeto.{{field}};
                    }
            """;
    }

    private string Predicate(CheckTest test)
    {
        var comparison = new UnsignedComparison().Operator(test.Relation);
        return $"    public bool {test.Method}(byte value) => value {comparison} {test.Limit};";
    }
}
