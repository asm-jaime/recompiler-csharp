namespace Recompiler.Core;

public sealed record SampleRead(uint Location, int Bits, string Register, bool Compare = false);
public sealed record BitCheck(string Register, int Bit);
public sealed record PollingLoop(InstructionEffect Read, InstructionEffect? Test, InstructionEffect Branch);

public sealed class PollingRecovery : IAnalysisPass<EffectGraph, PollingLoop>
{
    public IEnumerable<PollingLoop> Discover(EffectGraph graph)
    {
        foreach (var read in graph.Sites)
        {
            if (read.Sample is not { } sample)
            {
                continue;
            }
            InstructionEffect? test = null;
            var next = graph.At(read.Next);
            if (next?.Check is { } check)
            {
                if (sample.Compare || sample.Register != check.Register || check.Bit < 0 || check.Bit >= sample.Bits)
                {
                    continue;
                }
                test = next;
                next = graph.At(next.Next);
            }
            if (next is { Kind: EffectKind.BranchIfZero or EffectKind.BranchIfNotZero } branch &&
                branch.Target == read.Address)
            {
                yield return new PollingLoop(read, test, branch);
            }
        }
    }
}

public sealed class PollingSource(PollingLoop loop)
{
    public string Write(string name)
    {
        var sample = loop.Read.Sample!;
        var type = sample.Bits switch
        {
            8 => "byte",
            16 => "ushort",
            32 => "uint",
            _ => throw new NotSupportedException()
        };
        var check = loop.Test?.Check;
        var bit = "";
        var condition = "value == 0";
        if (sample.Compare)
        {
            condition = "value == expected";
        }
        else if (check != null)
        {
            bit = $"public int Bit => {check.Bit};\n\n        ";
            condition = "(value & (1u << Bit)) == 0";
        }
        var repeat = loop.Branch.Kind switch
        {
            EffectKind.BranchIfZero => "matches",
            EffectKind.BranchIfNotZero => "!matches",
            _ => throw new NotSupportedException()
        };
        return $$"""
            namespace Recovered
            {
                public sealed class {{name}}
                {
                    {{bit}}public bool KeepWaiting(bool matches) => {{repeat}};

                    public int? ReadsUntilReady(System.Func<{{type}}> read, int limit, {{type}} expected = 0)
                    {
                        for (var count = 0; count < limit; count++)
                        {
                            var value = read();
                            if (!KeepWaiting({{condition}}))
                            {
                                return count + 1;
                            }
                        }
                        return null;
                    }
                }
            }
            """;
    }
}
