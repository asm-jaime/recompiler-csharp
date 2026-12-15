using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace Retro.Modding;

public enum Capability { Amount, HorizontalCommit, ReturnedAction, CellEntry }

public sealed class ModLoader
{
    public const string Contract = "retro.gameplay/1";

    public ModPlan Load(string directory, string image, IReadOnlyDictionary<string, Capability> capabilities)
    {
        var folder = Path.Combine(directory, "mods");
        if (!Directory.Exists(folder))
        {
            return new ModPlan([]);
        }
        var trust = Path.Combine(directory, "trusted-mods.txt");
        var approved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(trust))
        {
            approved.UnionWith(File.ReadLines(trust).Select(line => line.Trim()));
        }
        try
        {
            var selection = Path.Combine(directory, "mod-winners.json");
            Dictionary<string, string>? winners = null;
            if (File.Exists(selection))
            {
                winners = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(selection));
            }
            var bindings = new List<Binding>();
            foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
            {
                if (Read(path, image, capabilities, approved) is { } binding)
                {
                    bindings.Add(binding);
                }
            }
            var selected = new BindingOrder().Resolve(bindings, winners).ToArray();
            var factories = selected.Select(binding => Prepare(binding, capabilities[binding.Target])).ToArray();
            return new ModPlan(factories.Select(create => create()));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Check the mod manifests and mod-winners.json. {error.Message}", error);
        }
    }

    private bool Supports(Capability capability, Operation operation) => capability switch
    {
        Capability.Amount => operation is Operation.Replace or Operation.Before or Operation.After or Operation.Add or Operation.Multiply,
        Capability.HorizontalCommit or Capability.CellEntry => operation == Operation.Restrict,
        Capability.ReturnedAction => operation == Operation.Replace,
        _ => false
    };

    private Binding? Read(string path, string image, IReadOnlyDictionary<string, Capability> capabilities,
        HashSet<string> approved)
    {
        try
        {
            return ReadManifest(path, image, capabilities, approved);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Check the JSON in {path}. {error.Message}", error);
        }
    }

    private Binding? ReadManifest(string path, string image, IReadOnlyDictionary<string, Capability> capabilities,
        HashSet<string> approved)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Use a JSON object for the manifest in {path}.");
        }
        if (!root.TryGetProperty("contract", out var version))
        {
            return null;
        }
        if (version.ValueKind != JsonValueKind.String || version.GetString() is not { } contract)
        {
            throw new InvalidDataException($"Specify contract as a string in {path}.");
        }
        if (!contract.StartsWith("retro.gameplay/", StringComparison.Ordinal))
        {
            return null;
        }
        if (contract != Contract)
        {
            throw new InvalidDataException($"Unsupported contract {contract} in {path}. Use {Contract}.");
        }
        var manifest = root.Deserialize<Manifest>(JsonSerializerOptions.Web)!;
        var id = manifest.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidDataException($"Specify a mod ID in {path}.");
        }
        if (manifest.Profiles?.GetValueOrDefault(image.ToLowerInvariant()) is not { } profile)
        {
            throw new InvalidDataException($"Mod {id} has no profile for image {image}. Install a matching profile or remove it.");
        }
        var target = profile.Target;
        if (string.IsNullOrWhiteSpace(target) || !capabilities.TryGetValue(target, out var capability))
        {
            throw new InvalidDataException($"Mod {id} requires missing target {target} on {image}. Check the generated capabilities.");
        }
        if (!Enum.TryParse<Operation>(manifest.Operation, out var operation) || operation.ToString() != manifest.Operation ||
            !Supports(capability, operation))
        {
            throw new InvalidDataException($"Mod {id} cannot use {manifest.Operation} on {target}. Choose an operation for {capability}.");
        }
        foreach (var (field, ids) in new[] { ("requires", manifest.Requires), ("conflicts", manifest.Conflicts) })
        {
            if (ids?.Any(string.IsNullOrWhiteSpace) == true)
            {
                throw new InvalidDataException($"Mod {id} on {target} needs nonempty IDs in {field}. Check {path}.");
            }
        }
        var assembly = Path.ChangeExtension(path, ".dll");
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(assembly);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Cannot read mod {id} on {target}. Check {assembly} or remove {path}.", error);
        }
        if (!approved.Contains(Convert.ToHexString(SHA256.HashData(bytes))))
        {
            throw new InvalidDataException($"Mod {id} on {target} lacks SHA-256 approval. Review the DLL before updating trusted-mods.txt.");
        }
        return new Binding(id, target, operation, new Package(bytes, profile.Settings ?? ""),
            manifest.Priority, manifest.Requires, manifest.Conflicts);
    }

    private Func<Binding> Prepare(Binding binding, Capability capability)
    {
        try
        {
            var package = (Package)binding.Modifier;
            var type = Assembly.Load(package.Bytes).GetType("Gameplay", true)!;
            if (!type.IsPublic || type.IsAbstract || !type.IsSubclassOf(typeof(Modifier)) ||
                type.GetConstructor([typeof(string)]) is not { } constructor ||
                constructor.GetParameters()[0].ParameterType != typeof(string))
            {
                throw new InvalidDataException("Expected a public Gameplay(string settings) derived from Retro.Modding.Modifier.");
            }
            var method = capability switch
            {
                Capability.HorizontalCommit => nameof(Modifier.CanCommitHorizontal),
                Capability.CellEntry => nameof(Modifier.CanEnterCell),
                Capability.ReturnedAction => nameof(Modifier.ChooseAction),
                _ => binding.Operation.ToString()
            };
            var expected = typeof(Modifier).GetMethod(method)!;
            if (!type.GetMethods().Any(candidate => candidate.DeclaringType != typeof(Modifier) &&
                candidate.GetBaseDefinition() == expected))
            {
                throw new InvalidDataException($"Use an override of {expected} for {binding.Operation}.");
            }
            return () => Activate(binding, constructor, package.Settings);
        }
        catch (Exception error)
        {
            throw new InvalidDataException($"Cannot load {binding.Id} on {binding.Target}. {error.GetBaseException().Message}", error);
        }
    }

    private Binding Activate(Binding binding, ConstructorInfo constructor, string settings)
    {
        try
        {
            return binding with { Modifier = (Modifier)constructor.Invoke([settings]) };
        }
        catch (Exception error)
        {
            throw new InvalidDataException($"Cannot start {binding.Id} on {binding.Target}. {error.GetBaseException().Message}", error);
        }
    }

    private sealed record Manifest(string Id, string Operation, Dictionary<string, Profile>? Profiles,
        int Priority = 0, string[]? Requires = null, string[]? Conflicts = null);
    private sealed record Profile(string Target, string? Settings);
    private sealed class Package(byte[] bytes, string settings) : Modifier
    {
        public byte[] Bytes => bytes;
        public string Settings => settings;
    }
}
