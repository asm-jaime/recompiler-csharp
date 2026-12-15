using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using NesRecompiler.Runtime;
using Retro.Modding;

namespace NesRecompiler.Host;

public sealed class GameMods
{
    public const string Contract = "nes.gameplay/1";

    public void Install(string directory, DendyConsole console, IRecompiledProgram? program = null)
    {
        var sites = program?.HorizontalSites ?? [];
        var actions = program?.ActionSites ?? [];
        var cells = program?.CellSites ?? [];
        ModPlan? plan = null;
        if (program is not null)
        {
            var capabilities = program.AmountTargets.ToDictionary(target => target, _ => Capability.Amount);
            foreach (var site in sites)
            {
                capabilities[site.Target] = Capability.HorizontalCommit;
            }
            foreach (var action in actions)
            {
                capabilities[action.Target] = Capability.ReturnedAction;
            }
            foreach (var cell in cells)
            {
                capabilities[cell.Target] = Capability.CellEntry;
            }
            plan = new ModLoader().Load(directory, console.ImageSha256, capabilities);
            program.BindAmounts(plan.Amount);
            foreach (var cell in cells)
            {
                cell.Bind((x, y, request) => plan.CanEnterCell(cell.Target, new Position(x, y), request switch
                {
                    MovementHeading.Up => Direction.Up,
                    MovementHeading.Down => Direction.Down,
                    MovementHeading.Left => Direction.Left,
                    MovementHeading.Right => Direction.Right,
                    _ => Direction.Unknown
                }, originalAllowed: true));
            }
        }
        var folder = Path.Combine(directory, "mods");
        var trust = Path.Combine(directory, "trusted-mods.txt");
        if (!Directory.Exists(folder) || !File.Exists(trust))
        {
            return;
        }
        try
        {
            var approved = File.ReadLines(trust).Select(line => line.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal))
            {
                try
                {
                    Load(path, approved, console);
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"Skipping {Path.GetFileName(path)}. {error.GetBaseException().Message}");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Cannot read gameplay mods. {error.Message}");
        }
        foreach (var site in sites)
        {
            if (plan is not null && plan.Restricts(site.Target))
            {
                console.BeforeInstruction(site.Offset, new HorizontalRestriction(site, plan).Apply);
            }
        }
        foreach (var action in actions)
        {
            if (plan is not null && plan.Replaces(action.Target))
            {
                console.BeforeInstruction(action.Offset, new ActionReplacement(action, plan).Apply);
            }
        }
    }

    private sealed class ActionReplacement(ActionSite site, ModPlan plan)
    {
        public void Apply(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
        {
            var result = registers[0];
            if (pc != site.Pc || result != site.DecreaseX && result != site.IncreaseX)
            {
                return;
            }
            var original = result switch
            {
                var value when value == site.DecreaseX => HorizontalAction.DecreaseX,
                _ => HorizontalAction.IncreaseX
            };
            var entry = new Position(ram[site.EntryX], ram[site.EntryY]);
            var other = new Position(ram[site.OtherX], ram[site.OtherY]);
            var choice = new ActionChoice(ram[site.Selector], entry, other, original);
            registers[0] = plan.ChooseAction(site.Target, choice) switch
            {
                HorizontalAction.DecreaseX => site.DecreaseX,
                HorizontalAction.IncreaseX => site.IncreaseX,
                _ => result
            };
        }
    }

    private sealed class HorizontalRestriction(HorizontalSite site, ModPlan plan)
    {
        public void Apply(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
        {
            var slot = registers[1];
            if (pc != site.Pc || slot != ram[site.Selector] || !site.Slots.Contains(slot))
            {
                return;
            }
            var facing = site.Decode(ram[site.Heading + slot]) switch
            {
                MovementHeading.Up => Direction.Up,
                MovementHeading.Down => Direction.Down,
                MovementHeading.Left => Direction.Left,
                MovementHeading.Right => Direction.Right,
                MovementHeading.None => Direction.None,
                _ => Direction.Unknown
            };
            var current = new Position(ram[site.Column + slot], ram[site.Row + slot]);
            var proposal = new Position(registers[0], ram[site.ProposedRow]);
            var actor = new Actor(slot, facing, current);
            var allowed = plan.CanCommitHorizontal(site.Target, actor, proposal, originalAllowed: true);
            registers[0] = site.Commit((byte)current.X, registers[0], allowed);
        }
    }

    private void Load(string path, HashSet<string> approved, DendyConsole console)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var manifest = document.RootElement;
        if (manifest.GetProperty("contract").GetString() != Contract ||
            !manifest.GetProperty("profiles").TryGetProperty(console.ImageSha256.ToLowerInvariant(), out var profile))
        {
            return;
        }
        var frame = profile.TryGetProperty("frame", out var enabled) && enabled.GetBoolean();
        var offsets = new HashSet<int>();
        if (profile.TryGetProperty("before", out var hooks))
        {
            foreach (var entry in hooks.EnumerateArray())
            {
                if (!int.TryParse(entry.GetString(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var offset)
                    || offset < 0 || offset >= console.ProgramSize || !offsets.Add(offset))
                {
                    throw new InvalidDataException("Invalid or repeated PRG offset.");
                }
            }
        }
        if (!frame && offsets.Count == 0)
        {
            throw new InvalidDataException("No hooks selected.");
        }
        var settings = "";
        if (profile.TryGetProperty("settings", out var value))
        {
            settings = value.GetString() ?? "";
        }

        var bytes = File.ReadAllBytes(Path.ChangeExtension(path, ".dll"));
        if (!approved.Contains(Convert.ToHexString(SHA256.HashData(bytes))))
        {
            throw new InvalidDataException("DLL SHA-256 missing from trusted-mods.txt.");
        }
        var type = Assembly.Load(bytes).GetType("GameplayV1", throwOnError: true)!;
        var constructor = type.GetConstructor([typeof(string)]);
        if (!type.IsPublic || type.IsAbstract || type.ContainsGenericParameters || constructor is null ||
            constructor.GetParameters()[0].ParameterType != typeof(string))
        {
            throw new InvalidDataException("Expected public GameplayV1(string settings).");
        }
        MethodInfo? onFrame = null;
        MethodInfo? before = null;
        if (frame)
        {
            onFrame = Callback<FrameHook>(type, "OnFrame");
        }
        if (offsets.Count > 0)
        {
            before = Callback<InstructionHook>(type, "BeforeInstruction");
        }
        var instance = constructor.Invoke([settings]);
        var name = Path.GetFileNameWithoutExtension(path);
        var mod = new Mod(name, onFrame?.CreateDelegate<FrameHook>(instance), before?.CreateDelegate<InstructionHook>(instance));
        if (frame)
        {
            console.FrameStarting += mod.StartFrame;
        }
        foreach (var offset in offsets)
        {
            console.BeforeInstruction(offset, mod.Invoke);
        }
        Console.Error.WriteLine($"Loaded {Contract} mod {name}.");
    }

    private MethodInfo Callback<T>(Type type, string name) where T : Delegate
    {
        var parameters = typeof(T).GetMethod("Invoke")!.GetParameters().Select(p => p.ParameterType).ToArray();
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.ExactBinding, parameters);
        if (method is null || method.ReturnType != typeof(void) || method.ContainsGenericParameters)
        {
            throw new InvalidDataException($"Invalid {name} callback for {Contract}.");
        }
        return method;
    }

    private sealed class Mod(string name, FrameHook? onFrame, InstructionHook? before)
    {
        private readonly byte[] work = new byte[2048];
        private bool disabled;

        public void StartFrame(int frame, Span<byte> ram, Span<byte> pads)
        {
            Invoke(frame, 0, -1, ram, pads);
        }

        public void Invoke(int frame, int pc, int offset, Span<byte> ram, Span<byte> values)
        {
            if (disabled)
            {
                return;
            }
            ram.CopyTo(work);
            Span<byte> pending = stackalloc byte[values.Length];
            values.CopyTo(pending);
            try
            {
                if (offset < 0)
                {
                    onFrame!(frame, work, pending);
                }
                else
                {
                    before!(frame, pc, offset, work, pending);
                }
            }
            catch (Exception error)
            {
                disabled = true;
                Console.Error.WriteLine($"Disabled gameplay mod {name} at frame {frame}. {error.Message}");
                return;
            }
            work.CopyTo(ram);
            pending.CopyTo(values);
        }
    }
}
