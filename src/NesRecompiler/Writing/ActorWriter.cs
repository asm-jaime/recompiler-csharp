using NesRecompiler.Discovery;

namespace NesRecompiler.Writing;

internal sealed partial class GameplayWriter
{
    private void WriteActors(Dictionary<string, string> files)
    {
        if (map.ActorTables.Count == 0)
        {
            return;
        }
        views.Add("public enum StepDirection { Unknown, None, Up, Down, Left, Right }");
        methods.Add("""
                public readonly record struct StepExample(int Frame, int Slot, StepDirection P1Request,
                    StepDirection Proposal, byte X, byte Y, byte ProposedX, byte ProposedY,
                    int DisplacementX, int DisplacementY, byte[] Checks, bool Committed);

                public readonly record struct P1Probe(StepDirection Button, int HeldFrom, int FirstDifference, int Slot);

                public readonly record struct DrawingExample(int UploadFrame, int Slot, int Sprite,
                    byte X, byte Y, byte ScreenX, byte ScreenY);
            """);
        summary.Add("Read Decisions.cs for observed slots, step examples and drawing copies. See Views.cs for live fields.");
        summary.Add("SkippedPair means return without these stores. An idle frame alone gives no reason for a stop.");
        summary.Add("Observed methods summarize branch paths. Null means unknown or conflicting evidence.");
        summary.Add("Checks lists bytes in first-use order on this path. Follow movement.tsv to branches and decisions.tsv.");
        summary.Add("Slots can be reused. A sprite number is a drawing destination and can change at each upload.");
        var rows = new List<string> { "Actor\tUploadFrame\tIndex\tSprite\tX\tY\tScreenX\tScreenY\tLoadX\tLoadY" };
        var emitted = new Dictionary<string, string>();
        foreach (var storage in map.ActorTables)
        {
            var key = $"Actor_{storage.X.Base:X4}_{storage.Y.Base:X4}";
            if (!emitted.TryGetValue(key, out var actor))
            {
                actor = Symbol(key, key);
                emitted.Add(key, actor);
                var x = Symbol(key + ".X", "X");
                var y = Symbol(key + ".Y", "Y");
                summary.Add($"The {actor} rule runs only on the original write path. Use return proposedX to keep it or");
                summary.Add($"return actor.{x} to keep the current horizontal position. The vertical write still runs.");
                methods.Add($$"""
                        public bool ChangesPosition({{actor}} actor, byte proposedX, byte proposedY)
                        {
                            return actor.{{x}} != proposedX || actor.{{y}} != proposedY;
                        }
                    """);
                views.Add($$"""
                    public readonly ref struct {{actor}}(ReadOnlySpan<byte> memory, int index)
                    {
                        private readonly ReadOnlySpan<byte> ram = memory;
                        public int Index => index;
                        public byte {{x}} => ram[0x{{storage.X.Base:X4}} + index];
                        public byte {{y}} => ram[0x{{storage.Y.Base:X4}} + index];
                    {{InputResponse(files, storage, key, actor)}}
                    {{Heading(storage, key, actor)}}
                    }
                    """);
                WriteLiveActors(files, storage, actor);
                WriteDrawingHelpers(files, storage, actor);
                WriteChecks(files, storage, actor);
                WriteRoster(files, storage, actor);
                var firstSteps = storage.Movements.GroupBy(step => step.Index)
                    .ToDictionary(group => group.Key, group => group.First().Frame);
                var drawings = storage.Drawings.Where(draw => draw.X.Frame >= firstSteps.GetValueOrDefault(draw.X.Index))
                    .GroupBy(draw => draw.X.Index).OrderBy(group => group.Key)
                    .SelectMany(group => group.DistinctBy(draw => draw.Slot).Take(2)).Take(16)
                    .Select(draw => $"        new(UploadFrame: {draw.Frame}, Slot: {draw.X.Index}, Sprite: {draw.Slot}, " +
                        $"X: {draw.X.Value}, Y: {draw.Y.Value}, ScreenX: {draw.ScreenX}, ScreenY: {draw.ScreenY}),");
                methods.Add($$"""
                        public int[] ObservedSlotsFor{{actor}}() => [{{string.Join(", ", storage.Indices)}}];

                        public DrawingExample[] DrawingsFor{{actor}}() =>
                        [
                    {{string.Join("\n", drawings)}}
                        ];
                    """);
                foreach (var draw in storage.Drawings)
                {
                    rows.Add($"{actor}\t{draw.Frame}\t{draw.X.Index}\t{draw.Slot}\t{draw.X.Value}\t{draw.Y.Value}\t" +
                        $"{draw.ScreenX}\t{draw.ScreenY}\t{draw.X.Load.Id}\t{draw.Y.Load.Id}");
                }
            }
            var decision = $"CommitX_{storage.SaveX.Id}";
            var name = Symbol(decision, decision);
            WriteCommit(storage, actor, name);
            WriteMovement(storage, actor, name);
            WriteExamples(storage, name);
        }
        files["drawing.tsv"] = string.Join(Environment.NewLine, rows);
        files["movement.tsv"] = string.Join(Environment.NewLine, movements);
    }

    private void WriteCommit(ActorStorage storage, string actor, string name)
    {
        var save = storage.SaveX;
        var slots = string.Join(" or ", storage.Indices);
        summary.Add($"{name} updates {actor} at observed indices {slots}. See drawing.tsv for sprite copies.");
        foreach (var call in storage.Selector.ActiveCalls)
        {
            Record(name, "Caller", call);
        }
        foreach (var load in storage.Drawings.Select(draw => draw.X.Load).Distinct())
        {
            Record(name, "DrawX", load);
        }
        foreach (var load in storage.Drawings.Select(draw => draw.Y.Load).Distinct())
        {
            Record(name, "DrawY", load);
        }
        Record(name, "Index", storage.Selector);
        Record(name, "LoadX", storage.X.Load);
        Record(name, "LoadY", storage.Y.Load);
        Record(name, "ProposeX", storage.X.Scratch!);
        Record(name, "ProposeY", storage.Y.Scratch!);
        Record(name, "CommitX", save);
        Record(name, "CommitY", storage.SaveY);
        offsets.Add($"{save.Code.ProgramOffset:X5}");
        adapters.Add($$"""
                    if (offset == 0x{{save.Code.ProgramOffset:X5}} && pc == 0x{{save.Pc:X4}} &&
                        registers[1] is {{slots}} && registers[1] == ram[0x{{storage.Selector.Code.Operand:X2}}])
                    {
                        var actor = new {{actor}}(ram, registers[1]);
                        registers[0] = {{name}}(frame, actor, registers[0], ram[0x{{storage.Y.Scratch!.Code.Operand:X2}}]);
                    }
            """);
        rules.Add($$"""
                private byte {{name}}(int frame, {{actor}} actor, byte proposedX, byte proposedY)
                {
                    return proposedX;
                }
            """);
    }
}
