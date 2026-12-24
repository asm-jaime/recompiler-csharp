using System.Reflection;
using System.Security.Cryptography;
using Ps1Recompiler.Runtime;

namespace Ps1Recompiler.Host;

public sealed class ModLoader(Assembly assembly)
{
    private const string TrustFile = "trusted-mods.txt";

    public IReadOnlyList<string> Install(Ps1Console console, string root, string? version = null)
    {
        if (version is not null && !Directory.Exists(Path.Combine(root, version)))
        {
            throw new ArgumentException($"There is no mod folder {Path.Combine(root, version)}.");
        }

        var installed = new List<string>();
        var types = LoadLibraries(root).Prepend(assembly).SelectMany(library => library.GetTypes());
        foreach (var type in types.Where(type => type.IsClass && !type.IsAbstract && type.IsAssignableTo(typeof(IGameMod))))
        {
            var mod = (IGameMod)Activator.CreateInstance(type)!;
            var name = mod.Name;
            if (version is not null && (version == name || version.StartsWith(name + "-")))
            {
                name = version;
            }

            var folder = Path.Combine(root, name);
            if (Directory.Exists(folder))
            {
                mod.Install(console, folder);
                installed.Add(name);
            }
        }

        if (version is not null && !installed.Contains(version))
        {
            throw new ArgumentException($"No approved mod uses the folder {Path.Combine(root, version)}.");
        }

        return installed;
    }

    private List<Assembly> LoadLibraries(string root)
    {
        var libraries = new List<Assembly>();
        if (!Directory.Exists(root))
        {
            return libraries;
        }

        var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trust = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar))!, TrustFile);
        if (File.Exists(trust))
        {
            approved.UnionWith(File.ReadLines(trust).Select(line => line.Trim()));
        }

        var paths = Directory.EnumerateDirectories(root).SelectMany(folder => Directory.EnumerateFiles(folder, "*.dll"));
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            var contents = File.ReadAllBytes(path);
            var digest = Convert.ToHexStringLower(SHA256.HashData(contents));
            if (approved.Contains(digest))
            {
                libraries.Add(Assembly.Load(contents));
            }
            else
            {
                Console.Error.WriteLine($"Mod {path} is not approved. Add {digest} to {TrustFile} to use it.");
            }
        }

        return libraries;
    }
}
