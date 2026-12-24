using Ps1Recompiler.Discovery;
using Recompiler.Core;

namespace Ps1Recompiler;

public sealed class Ps1Pipeline(IEnumerable<IAnalysisPass<ProgramMap, DataFinding>> passes)
{
    private readonly RecompilationPipeline<ProgramMap, DataFinding, ProgramData> pipeline = new(new ProgramDiscovery().Discover, passes, new DataResolver().Resolve);

    public Ps1Pipeline() : this([new FixedFieldDiscovery(), new TableDiscovery(), new AmountDiscovery()])
    {
    }

    public Compilation<ProgramMap, ProgramData> Compile(byte[] executable)
    {
        return pipeline.Compile(executable);
    }

    public Compilation<ProgramMap, ProgramData> Compile(ProgramImage image, IEnumerable<uint> late)
    {
        return Analyze(new ProgramDiscovery().Discover(image, late));
    }

    public Compilation<ProgramMap, ProgramData> Compile(LoadedImage image)
    {
        return Analyze(new ProgramDiscovery().Discover(image));
    }

    public Compilation<ProgramMap, ProgramData> Analyze(ProgramMap program)
    {
        return pipeline.Analyze(program);
    }
}
