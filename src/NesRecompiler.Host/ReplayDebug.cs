using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

internal sealed class ReplayDebug : IRecompiledProgram
{
    private readonly DendyConsole console;
    private readonly IRecompiledProgram program;
    private readonly Dictionary<(int Offset, ushort Pc), (string Method, string Source)> routines = [];
    private readonly Dictionary<(int Offset, ushort Pc), RuleLocation> rules = [];
    private readonly string? breakRule;
    private readonly int first = 1;
    private readonly int last;
    private readonly int? watch;
    private readonly int? breakpoint;
    private readonly (int Start, int End)? ram;
    private readonly int saveFrame;
    private readonly string? savePath;
    private CpuState state;
    private int offset;
    private int frame;

    public byte? InitialFrameCounter => program.InitialFrameCounter;
    public RuleCoverage? Coverage { get; }
    public Replay Input { get; }
    public int ResumeFrame { get; }
    public bool Stopped { get; private set; }

    public ReplayDebug(DendyConsole console, IRecompiledProgram program, string count, string[] options, string mapPath)
    {
        this.console = console;
        this.program = program;
        last = int.Parse(count);
        var changes = new List<string>();
        string? loadPath = null;
        for (var index = 0; index < options.Length; index++)
        {
            string Next()
            {
                if (++index >= options.Length)
                {
                    throw new FormatException("Missing replay option value.");
                }
                return options[index];
            }
            switch (options[index])
            {
                case "--coverage":
                    Coverage = new RuleCoverage(Next(), console);
                    break;
                case "--frames":
                    (first, last) = Range(Next(), 10, 1, int.Parse(count));
                    break;
                case "--ram":
                    ram = Range(Next(), 16, 0, 0x7FF);
                    break;
                case "--watch-write":
                    watch = Range(Next(), 16, 0, 0x1FFF).Start & 0x7FF;
                    break;
                case "--break-rule":
                    breakRule = Next();
                    break;
                case "--break":
                    breakpoint = Range(Next(), 16, 0, console.ProgramSize - 1).Start;
                    break;
                case "--save-state":
                    saveFrame = Range(Next(), 10, 1, int.Parse(count)).Start;
                    savePath = Next();
                    break;
                case "--load-state":
                    loadPath = Next();
                    break;
                default:
                    changes.Add(options[index]);
                    break;
            }
        }
        Input = Replay.Parse(count, changes);
        if (loadPath is not null)
        {
            var lines = File.ReadAllLines(loadPath);
            if (lines.Length < 2 || lines[0] != $"{console.RegionName}/1 {console.ImageSha256}")
            {
                throw new InvalidDataException("Replay checkpoint does not match this cartridge.");
            }
            var saved = Replay.Parse(lines[1], lines.Skip(2));
            ResumeFrame = saved.Frames;
            if (ResumeFrame >= Input.Frames || Input.Changes.Keys.Any(key => key <= ResumeFrame) ||
                Input.Resets.Any(key => key <= ResumeFrame))
            {
                throw new FormatException("Use absolute frame numbers after the saved frame.");
            }
            Input.Resets.UnionWith(saved.Resets);
            foreach (var (key, buttons) in saved.Changes)
            {
                Input.Changes.Add(key, buttons);
                Input.Second.Add(key, saved.Second[key]);
                Input.Keyboard.Add(key, saved.Keyboard.GetValueOrDefault(key));
            }
        }
        if (savePath != null && saveFrame <= ResumeFrame)
        {
            throw new FormatException("Save after the loaded frame.");
        }
        if (watch != null || breakpoint != null || breakRule != null)
        {
            ReadRoutines(mapPath);
            if (program is IRuleMap map)
            {
                foreach (var location in map.RuleLocations)
                {
                    rules.Add((location.Offset, location.Pc), location);
                }
            }
            if (breakRule != null && !rules.Values.Any(location => location.Rule == breakRule))
            {
                throw new FormatException($"Unknown rule {breakRule}. Copy the exact Rule from --coverage for this build.");
            }
        }
        if (watch != null)
        {
            console.Cpu.BusAccessed += Watch;
        }
    }

    private (int Start, int End) Range(string text, int radix, int minimum, int maximum)
    {
        var parts = text.Split('-');
        var start = Convert.ToInt32(parts[0], radix);
        var end = Convert.ToInt32(parts[^1], radix);
        if (parts.Length > 2 || start < minimum || end < start || end > maximum)
        {
            throw new FormatException($"Invalid range {text}");
        }
        return (start, end);
    }

    private void ReadRoutines(string file)
    {
        if (!File.Exists(file))
        {
            return;
        }
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var columns = line.Split('\t');
            if (columns.Length < 8)
            {
                throw new InvalidDataException("Malformed instructions.tsv row.");
            }
            var source = columns.Length switch { >= 9 => " source=" + columns[8], _ => "" };
            foreach (var pc in columns[0].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                routines[(Convert.ToInt32(columns[1], 16), Convert.ToUInt16(pc, 16))] = (columns[7], source);
            }
        }
    }

    private string Registers()
    {
        var (name, source) = routines.GetValueOrDefault((offset, state.ProgramCounter), ("Unresolved", ""));
        var site = offset switch
        {
            -1 => "prg=interrupt routine=InterruptEntry",
            _ => $"prg={offset:X5} routine={name}"
        };
        if (rules.TryGetValue((offset, state.ProgramCounter), out var rule))
        {
            source += $" rule={rule.Rule} edit={rule.Source}";
        }
        return $"frame={frame} pc={state.ProgramCounter:X4} {site} " +
            $"A={state.Accumulator:X2} X={state.X:X2} Y={state.Y:X2} SP={state.StackPointer:X2} P={state.Status:X2}{source}";
    }

    private void Watch(BusAccess access)
    {
        if (frame >= first && frame <= last && access.Kind == BusAccessKind.Write &&
            access.Address < 0x2000 && (access.Address & 0x7FF) == watch)
        {
            Console.WriteLine($"{Registers()} write={watch:X4} value={access.Value:X2}");
        }
    }

    public void Step(RecompiledMachine machine)
    {
        state = machine.State;
        if (machine.InterruptPending || !machine.ExecutingProgramRom)
        {
            offset = -1;
            program.Step(machine);
            return;
        }
        offset = machine.ProgramOffset(0);
        if (offset == breakpoint || breakRule != null &&
            rules.TryGetValue((offset, state.ProgramCounter), out var rule) && rule.Rule == breakRule)
        {
            Console.WriteLine($"{Registers()} break");
            Dump();
            Stopped = true;
            throw new BreakReached();
        }
        program.Step(machine);
    }

    private sealed class BreakReached : Exception;

    public void DumpAtBoundary()
    {
        if (frame >= first && frame <= last && breakpoint == null && breakRule == null)
        {
            Dump();
        }
    }

    private void Dump()
    {
        if (ram is { } range)
        {
            var bytes = Enumerable.Range(range.Start, range.End - range.Start + 1)
                .Select(index => console.Peek((ushort)index).ToString("X2"));
            Console.WriteLine($"frame={frame} ram={range.Start:X4}-{range.End:X4} {string.Join(" ", bytes)}");
        }
    }

    public void Run(int number)
    {
        frame = number;
        var inspect = frame >= first && frame <= last;
        try
        {
            if (inspect && (watch != null || breakpoint != null || breakRule != null))
            {
                console.RunFrame(this);
            }
            else
            {
                console.RunFrame(program);
            }
        }
        catch (BreakReached)
        {
            return;
        }
        if (frame == saveFrame)
        {
            using var output = File.CreateText(savePath!);
            output.WriteLine($"{console.RegionName}/1 {console.ImageSha256}");
            output.WriteLine(frame);
            foreach (var reset in Input.Resets.Order())
            {
                if (reset <= frame)
                {
                    output.WriteLine($"{reset}=reset");
                }
            }
            foreach (var (key, value) in Input.Changes.OrderBy(change => change.Key))
            {
                if (key <= frame)
                {
                    output.WriteLine($"{key}={value:X2},{Input.Second[key]:X2}{Input.Keyboard.GetValueOrDefault(key).InputSuffix}");
                }
            }
        }
    }
}
