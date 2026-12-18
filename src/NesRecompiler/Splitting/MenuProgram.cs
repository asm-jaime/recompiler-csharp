using System.Runtime.Loader;
using NesRecompiler.Runtime;
using NesRecompiler.Writing;

namespace NesRecompiler.Splitting;

internal sealed class MenuProgram
{
    private FullProgramWriter? writer;
    private Type? type;

    public IRecompiledProgram Bind(NromCartridge cartridge)
    {
        writer ??= new FullProgramWriter(cartridge);
        if (type is null)
        {
            var context = new AssemblyLoadContext(null, isCollectible: true);
            try
            {
                type = new GeneratedAssembly().CompileType(writer.WriteReusable(), "RecompiledProgram", context);
            }
            finally
            {
                context.Unload();
            }
        }
        var bindings = writer.Bind(cartridge.ProgramRom.Span);
        return (IRecompiledProgram)Activator.CreateInstance(type, cartridge.ImageSha256, bindings)!;
    }
}
