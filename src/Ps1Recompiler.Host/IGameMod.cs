using Ps1Recompiler.Runtime;

namespace Ps1Recompiler.Host;

public interface IGameMod
{
    string Name { get; }

    void Install(Ps1Console console, string folder);
}
