using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteHorizontalSites(Dictionary<string, string> files)
    {
        if (map.Cartridge.HasBankedProgram)
        {
            return;
        }
        var sites = new List<string>();
        foreach (var storage in map.ActorTables.DistinctBy(storage => storage.SaveX.Id))
        {
            if (new DirectionRecovery().Find(storage) is not { } heading)
            {
                continue;
            }
            var save = storage.SaveX;
            var target = $"horizontal.ram-{storage.X.Base:X}-{storage.Y.Base:X}/1";
            var actor = symbols[$"Actor_{storage.X.Base:X4}_{storage.Y.Base:X4}"];
            modEdits[actor] = $"Modifier.CanCommitHorizontal can hold the X write after the original checks. Use {target}.";
            var commit = "";
            if (files.ContainsKey($"Recompiled/{actor}/TurnAdapter.cs"))
            {
                commit = $", Turn_{actor}.Movement.CommitHorizontal";
            }
            var directions = heading.Directions.OrderBy(pair => pair.Key)
                .Select(pair => $"                {pair.Key} => MovementHeading.{pair.Value},");
            sites.Add($$"""
                        new("{{target}}", 0x{{save.Code.ProgramOffset:X}}, 0x{{save.Pc:X4}},
                            0x{{storage.Selector.Code.Operand:X}}, [{{string.Join(", ", storage.Indices)}}],
                            0x{{storage.X.Base:X}}, 0x{{storage.Y.Base:X}}, 0x{{storage.Y.Scratch!.Code.Operand:X}},
                            0x{{heading.Field.Code.Operand:X}}, value => (value & 0x{{heading.Mask:X}}) switch
                            {
                {{string.Join("\n", directions)}}
                                _ => MovementHeading.Unknown
                            }{{commit}}),
                """);
            summary.Add($"Typed Restrict target {target} applies to {symbols[$"CommitX_{save.Id}"]} on the horizontal write path.");
        }
        if (sites.Count == 0)
        {
            return;
        }
        files["Recompiled/HorizontalSites.cs"] = $$"""
            using NesRecompiler.Runtime;

            public sealed partial class RecompiledProgram
            {
                public HorizontalSite[] HorizontalSites =>
                [
            {{string.Join("\n", sites)}}
                ];
            }
            """;
    }
}
