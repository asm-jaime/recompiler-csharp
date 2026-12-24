using System.Text;
using Ps1Recompiler.Discovery;
using Ps1Recompiler.Runtime.Processor;
using Recompiler.Core;

namespace Ps1Recompiler;

public sealed record WrittenFunction(uint Address, string File, IReadOnlyList<Region> Regions);

public sealed record WrittenProgram(IReadOnlyDictionary<string, string> Files, IReadOnlyList<WrittenFunction> Functions, AmountBindings Amounts,
    IReadOnlyDictionary<uint, string> Rules);

public sealed class ProgramWriter(string scope = "")
{
    private readonly CodeFingerprint fingerprint = new();

    private string Folder => $"Recompiled/{scope}".TrimEnd('/');

    private string Space => $"RecompiledGame.{scope}".TrimEnd('.');

    public WrittenProgram Write(Compilation<ProgramMap, ProgramData> compilation, IReadOnlyList<string>? loaded = null)
    {
        var program = compilation.Program;
        var data = compilation.Analysis;
        var names = new SourceNames(program, data);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var bindings = new AmountBindings();
        var rules = new Dictionary<uint, string>();
        foreach (var update in data.Updates)
        {
            var name = $"Update{update.Change.Address:X8}";
            rules.Add(update.Change.Address, name);
            bindings.Add(update, name);
            files.Add($"{Folder}/Rules/{name}.cs", Scoped(new RegisterUpdateSource(update).Write(name)));
        }

        files.Add($"{Folder}/Rules/AmountRules.cs", Scoped(bindings.Write()));
        var amounts = rules.ToDictionary(rule => rule.Key, rule => $"Amounts.{rule.Value}.Amount");
        var functions = new List<WrittenFunction>();
        foreach (var group in program.Blocks.Values.GroupBy(block => program.FunctionOf(block.Address)).OrderBy(group => group.Key))
        {
            var regions = new RegionWriter(program, names, amounts).Write(group.Key, group.ToArray());
            var file = $"{Folder}/Functions/{group.Key >> 16:X4}/Function{group.Key:X8}.cs";
            files.Add(file, Source(program.Image, group.Key, regions));
            functions.Add(new WrittenFunction(group.Key, file, regions));
        }

        files.Add($"{Folder}/Data/Functions.cs", Constants("Functions", program.Functions.Select(address => ($"Function{address:X8}", address))));
        files.Add($"{Folder}/Data/Ram.cs", Constants("Ram", data.Loose.Select(field => (names.Field(field.Address, field.Width), field.Address))));
        foreach (var group in data.Groups)
        {
            files.Add($"{Folder}/Data/{names.Group(group)}.cs", Constants(names.Group(group), group.Fields.Select(field => (names.Field(field.Address, field.Width), field.Address))));
        }

        var calls = string.Concat(functions.Select(function => $"        Register{function.Address:X8}(code);\n"));
        var parts = loaded ?? [];
        var others = string.Concat(parts.Select(part => $"        {part}.Register(code);\n"));
        var members = string.Concat(parts.Select(part => $"    public {part}.RecompiledProgram {part} {{ get; }} = new();\n\n"));
        var targets = string.Concat(parts.Select(part => $".Union({part}.AmountTargets)"));
        var binds = string.Concat(parts.Select(part => $"        {part}.BindAmounts(amount);\n"));
        files.Add($"{Folder}/RecompiledProgram.cs", $$"""
            using System.Linq;
            using Ps1Recompiler.Runtime.Processor;

            namespace {{Space}};

            public sealed partial class RecompiledProgram : IRecompiledProgram
            {
                public {{$"Recovered.{scope}".TrimEnd('.')}}.AmountRules Amounts { get; } = new();

            {{members}}    public string[] AmountTargets => Amounts.Targets{{targets}}.Order(StringComparer.Ordinal).ToArray();

                public void BindAmounts(Func<string, uint, uint, uint> amount)
                {
                    Amounts.Bind(amount);
            {{binds}}    }

                public void Register(CodeCache code)
                {
            {{calls}}{{others}}    }
            }

            """);
        return new WrittenProgram(files, functions, bindings, rules);
    }

    private string Source(ICodeImage image, uint function, IReadOnlyList<Region> regions)
    {
        var text = new StringBuilder();
        text.Append($"using Ps1Recompiler.Runtime.Processor;\n\nnamespace {Space};\n\npublic sealed partial class RecompiledProgram\n{{\n");
        text.Append($"    private void Register{function:X8}(CodeCache code)\n    {{\n");
        foreach (var region in regions)
        {
            var words = Enumerable.Range(0, region.Length).Select(index => image.ReadWord(region.Address + (uint)index * 4) ?? 0);
            var loops = region.Loops.ToString().ToLowerInvariant();
            text.Append($"        code.Add(0x{region.Address:X8}, {region.Length}, {region.Cost}, 0x{fingerprint.Compute(words):X16}, {region.Name}, {loops});\n");
        }

        text.Append("    }\n");
        foreach (var region in regions)
        {
            text.Append($"\n    private uint {region.Name}(Cpu cpu)\n    {{\n");
            foreach (var line in region.Lines)
            {
                if (line.Length > 0)
                {
                    text.Append("        ").Append(line);
                }

                text.Append('\n');
            }

            text.Append("    }\n");
        }

        return text.Append("}\n").ToString();
    }

    private string Scoped(string rules)
    {
        return rules.Replace("namespace Recovered", $"namespace Recovered.{scope}".TrimEnd('.')) + "\n";
    }

    private string Constants(string type, IEnumerable<(string Name, uint Address)> values)
    {
        var lines = values.Select(value => $"    public const uint {value.Name} = 0x{value.Address:X8};\n");
        return $"namespace {Space};\n\npublic sealed class {type}\n{{\n{string.Concat(lines)}}}\n";
    }
}
