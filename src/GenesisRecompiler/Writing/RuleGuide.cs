using GenesisRecompiler.Discovery;
using Recompiler.Core;

namespace GenesisRecompiler.Writing;

internal sealed class RuleGuide
{
    public GraphicGuide Graphics { get; } = new();
    private readonly Dictionary<string, string> edits = [];
    private readonly Dictionary<uint, string> names = [];
    private readonly Dictionary<string, List<string>> calls = [];

    public void Add(string name, string edit, params uint[] addresses)
    {
        edits.Add(name, edit);
        calls.Add(name, []);
        foreach (var address in addresses)
        {
            names.Add(address, name);
        }
    }

    public void Locate(Routine routine, string file)
    {
        Graphics.Locate(routine, file);
        foreach (var instruction in routine.Instructions)
        {
            if (names.TryGetValue(instruction.Address, out var name))
            {
                calls[name].Add($"  Recompiled/{file}  Routine{routine.Entry:X6}  instruction {instruction.Address:X6}");
            }
        }
    }

    public void Write(Dictionary<string, string> files, GenesisProfile profile, string project, AmountBindings amounts)
    {
        var overview = new List<string>
        {
            profile.ToString(),
            "",
            "Start in Recompiled/RecompiledProgram.cs at Run for dispatch or Resume for a continuation.",
            "The timed routines own registers, memory, interrupts and device operations.",
            "Open recovery.tsv after --script for visits by 68000 instruction.",
            "Rule links to a portable method. Hardware marks observed device access. Fallback stays in timed code."
        };
        if (edits.Count > 0)
        {
            overview.Add($"Open Recompiled/Rules/README.txt to follow {edits.Count} portable rules to their callers.");
            overview.Add("After a scripted run, open rule-visits.tsv in the output folder to see which rules ran.");
            files["Recompiled/Rules/README.txt"] = Rules(profile, amounts);
        }
        else
        {
            overview.Add("No portable rules matched. Follow the timed routines in Recompiled/.");
        }
        overview.Add("");
        overview.Add($"Build with dotnet build {project}.csproj -c Release");
        overview.Add("Replay the same input after a change with");
        overview.Add($"  dotnet run -c Release --project {project}.csproj -- --script SCRIPT_FILE OUTPUT_FOLDER ROM_FILE");
        overview.Add("");
        overview.Add("See Contracts/README.txt for the separate DLL build and approval steps.");
        overview.Add("--original bypasses DLLs and asset edits. Rebuild from a clean copy to undo C# edits.");
        files["map.txt"] = string.Join(Environment.NewLine, overview);
    }

    private string Rules(GenesisProfile profile, AmountBindings amounts)
    {
        var guide = new List<string>
        {
            profile.ToString(),
            "",
            "Copy Recompiled/Rules into a .NET 10 class library to run these rules with ordinary values.",
            "The timed game calls the listed members. The program keeps hardware effects in instruction order.",
            "Names come from decoded instruction addresses. The caller list shows possible paths.",
            "rule-visits.tsv counts calls by source file. A branch and its selected value can count separately."
        };
        if (amounts.Targets.Any())
        {
            guide.Add("Amounts/AmountRules.cs binds each DLL target to every listed use. See Contracts/README.txt.");
        }
        foreach (var (name, edit) in edits.OrderBy(pair => pair.Key))
        {
            guide.Add("");
            guide.Add($"Recovered.{name}  Recompiled/Rules/{name}.cs");
            guide.Add($"  {edit}");
            foreach (var target in amounts.TargetsFor(name))
            {
                guide.Add($"  DLL target {target}");
            }
            guide.AddRange(calls[name]);
        }
        return string.Join(Environment.NewLine, guide);
    }
}
