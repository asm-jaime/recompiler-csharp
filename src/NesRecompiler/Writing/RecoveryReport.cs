using NesRecompiler.Decoding;
using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteRecoveryReport(Dictionary<string, string> files)
    {
        if (map.RamAudio.Count > 0)
        {
            var writes = new List<string> { "RAM\tPort\tVisits" };
            foreach (var (write, visits) in map.RamAudio.OrderBy(pair => pair.Key))
            {
                writes.Add($"{write.Origin:X4}\t{write.Port:X4}\t{visits}");
            }
            files["ram-audio.tsv"] = string.Join(Environment.NewLine, writes);
        }
        if (map.RamJumps.Count > 0)
        {
            var jumps = new List<string> { "RAM\tTargetCPU\tTargetPRG\tVisits" };
            foreach (var (jump, visits) in map.RamJumps.OrderBy(pair => pair.Key))
            {
                jumps.Add($"{jump.Origin:X4}\t{jump.Target:X4}\t{jump.Offset:X5}\t{visits}");
            }
            files["ram-jumps.tsv"] = string.Join(Environment.NewLine, jumps);
        }
        var rules = bindings.ToDictionary(binding => binding.Code, binding => $"{binding.Name}.{binding.Member}");
        var rows = new List<string>
        {
            "Console\tRegion\tCPU\tPRG\tOperandPRG\tHighPRG\tVisits\tBinding\tDetail\tDeviceAccesses\tSource"
        };
        foreach (var site in map.Sites.OrderBy(site => site.Code.ProgramOffset).ThenBy(site => site.Pc)
            .ThenBy(site => site.Code.OperandOffset).ThenBy(site => site.Code.HighOffset))
        {
            var code = site.Code;
            var (binding, detail) = Classify(site, rules);
            rows.Add($"NES\tDendy\t{site.Pc:X4}\t{code.ProgramOffset:X5}\t{code.OperandOffset:X5}\t{code.HighOffset:X5}" +
                $"\t{site.Visits}\t{binding}\t{detail}\t{site.DeviceAccesses}\t{locations[code]}");
        }
        files["recovery.tsv"] = string.Join(Environment.NewLine, rows);
    }

    private (string Binding, string Detail) Classify(TraceSite site, Dictionary<Instruction, string> rules)
    {
        var code = site.Code;
        if (rules.TryGetValue(code, out var member))
        {
            return ("Rule", member);
        }
        if (routineBodies.TryGetValue(code, out var routine))
        {
            return ("Adapter", routine);
        }
        if (Operations.ContainsKey(code))
        {
            return ("Adapter", "Timed rule input");
        }
        if (map.Cartridge.HasBankedProgram &&
            (code.OperandOffset != null && site.Pc % 8192 == 8191 ||
             code.HighOffset != null && site.Pc % 8192 == 8190))
        {
            return ("Fallback", "Split fetch");
        }
        if (site.DeviceAccesses > 0)
        {
            return ("Hardware", "Device access");
        }
        if (map.Cartridge.HasBankedProgram)
        {
            return ("Fallback", "Banked mapping");
        }
        return ("Fallback", "No recovered rule");
    }
}
