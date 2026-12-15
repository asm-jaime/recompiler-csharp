namespace Recompiler.Core;

public sealed class AmountBindings
{
    private readonly List<(string Target, string Name, string Maximum)> rules = [];
    public IEnumerable<string> Targets => rules.Select(rule => rule.Target).Distinct().Order(StringComparer.Ordinal);

    public void Add(RegisterUpdate update, string name)
    {
        var field = update.Load.Field!;
        var operation = update.Change.Delta switch { > 0 => "add", _ => "subtract" };
        var maximum = field.Bits switch
        {
            8 => "byte.MaxValue",
            16 => "ushort.MaxValue",
            32 => "uint.MaxValue",
            _ => throw new NotSupportedException()
        };
        var location = $"{field.BaseRegister ?? "ram"}-{field.Offset:X}";
        if (field.Index is { } index)
        {
            location += $"-{index}-{field.IndexBits}";
        }
        var target = $"amount.{location}.u{field.Bits}.{operation}-{Math.Abs(update.Change.Delta)}/1";
        rules.Add((target, name, maximum));
    }

    public string ProgramMembers() => """
            public Recovered.AmountRules Amounts { get; } = new();
            public string[] AmountTargets => Amounts.Targets;
            public void BindAmounts(System.Func<string, uint, uint, uint> amount) => Amounts.Bind(amount);
        """;

    public string Write()
    {
        var properties = rules.Select(rule => $"        public {rule.Name} {rule.Name} {{ get; }} = new();");
        var targets = Targets.Select(target => $"            \"{target}\",");
        var bindings = rules.Select(rule =>
            $"            {rule.Name}.ModifyAmount = value => amount(\"{rule.Target}\", value, {rule.Maximum});");
        return $$"""
            namespace Recovered
            {
                public sealed class AmountRules
                {
            {{string.Join("\n", properties)}}

                    public string[] Targets =>
                    [
            {{string.Join("\n", targets)}}
                    ];

                    public void Bind(System.Func<string, uint, uint, uint> amount)
                    {
            {{string.Join("\n", bindings)}}
                    }
                }
            }
            """;
    }
}
