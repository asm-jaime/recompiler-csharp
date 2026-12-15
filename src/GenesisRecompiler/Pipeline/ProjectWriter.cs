namespace GenesisRecompiler.Writing;

public sealed record WrittenProject(string ProjectFile, string Name, string Title, int Routines, IReadOnlyList<string> Files)
{
    public int DataGroups { get; init; }
    public int GroupedRoutines { get; init; }
    public int SharedRoutines { get; init; }
}

public sealed class ProjectWriter(GenesisPipeline pipeline)
{
    public ProjectWriter() : this(new GenesisPipeline())
    {
    }

    public WrittenProject Write(byte[] rom, string outputFolder, string? name, IReadOnlyDictionary<string, string> supportFiles)
    {
        var compilation = pipeline.Compile(rom);
        var amounts = new Recompiler.Core.AmountBindings();
        var guide = new RuleGuide();
        var sources = new RoutineSourceWriter { Guide = guide }.WriteFiles(compilation, ProjectFiles.ProgramClass, amounts);
        var project = new ProjectFiles().Write(rom, outputFolder, name, supportFiles, sources, compilation.Program.Routines.Count, amounts, guide);
        var data = compilation.Analysis;
        return project with
        {
            DataGroups = data.Groups.Count,
            GroupedRoutines = data.GroupsByRoutine.Count,
            SharedRoutines = data.GroupsByRoutine.Values.Count(groups => groups.Length > 1)
        };
    }
}
