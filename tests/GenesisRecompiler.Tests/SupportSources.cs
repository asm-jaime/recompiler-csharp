namespace GenesisRecompiler.Tests;

public sealed class SupportSources
{
    public IReadOnlyDictionary<string, string> Read()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (Directory.Exists(Path.Combine(root.FullName, "src", "GenesisRecompiler.Runtime")) is false)
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Cannot locate Genesis runtime sources.");
        }

        var sources = new Dictionary<string, string>();
        foreach (var (folder, prefix) in new[] { ("GenesisRecompiler.Runtime", "Runtime"), ("GenesisRecompiler.Host", "Host") })
        {
            var projectFolder = Path.Combine(root.FullName, "src", folder);
            foreach (var file in Directory.EnumerateFiles(projectFolder, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(projectFolder, file).Replace('\\', '/');
                if (relative.StartsWith("obj/") || relative.StartsWith("bin/"))
                {
                    continue;
                }

                sources[$"{prefix}/{relative}"] = File.ReadAllText(file);
            }
        }

        return sources;
    }
}
