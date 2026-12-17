using NesRecompiler;
using NesRecompiler.Cli;
using NesRecompiler.Discovery;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

if (args is ["--version"])
{
    Console.WriteLine(typeof(TraceCompiler).Assembly.GetName().Version!.ToString(3));
    return 0;
}

if (args is ["--help"])
{
    Console.WriteLine("""
        nes-recompile [--target nes] IMAGE OUT [hex-entry ...] [--names FILE] [--ram-trace FRAMES FILE]... [--movement-trace FRAMES FILE]... [--trace FRAMES [--probe-frame N] [--input FILE] | --static]
        nes-recompile [--target nes] IMAGE OUT --full
        Compile every PRG offset and generate live instruction handling for RAM and split operands.
        nes-recompile IMAGE OUT --split-camerica GROUP[@RESET] ...
        Write numbered mapper 71 images from verified 256 KiB PRG groups in menu order.
        Groups start at zero. Supply a four-digit hex reset only for a verified direct entry.
        Repeat --ram-trace before --trace to discover additional copied RAM code from separate cold boots.
        Repeat --movement-trace before --trace to find complete movement and slot action paths on separate cold boots.
        nes-recompile [--target genesis] IMAGE OUT [NAME]
        nes-recompile --target genesis --help
        Detect iNES and SEGA headers automatically. Specify the target for ambiguous images.
        """);
    return 0;
}

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: nes-recompile image.nes output-directory [hex-entry ...] [--mmc3-banks first-prg count-prg first-chr count-chr] [--names FILE] [--ram-trace frames file]... [--movement-trace frames file]... [--trace frames [--probe-frame N] [--input FILE] [frame=buttons ...] | --static]");
    return 2;
}

try
{
    var selectedTarget = new TargetSelection().Resolve(args);
    args = selectedTarget.Arguments;
    if (selectedTarget.Genesis)
    {
        return new GenesisRecompiler.Cli.GenesisCommand().Run(args);
    }
    var output = Path.GetFullPath(args[1]);
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    {
        throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {output}");
    }

    if (args is [_, _, "--split-camerica", .. var slots])
    {
        var games = new CamericaSplit().Extract(File.ReadAllBytes(args[0]), slots);
        Directory.CreateDirectory(output);
        for (var index = 0; index < games.Length; index++)
        {
            var path = Path.Combine(output, $"{index + 1:D2}.nes");
            using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
            stream.Write(games[index]);
            Console.WriteLine($"Slot {index + 1} from group {slots[index]} -> {path}");
        }
        return 0;
    }
    var entries = args.Skip(2).TakeWhile(value => !value.StartsWith("--")).Select(value => Convert.ToUInt16(value, 16)).ToArray();
    var options = args.Skip(2 + entries.Length).ToArray();
    var image = File.ReadAllBytes(args[0]);
    var selected = options is ["--mmc3-banks", ..];
    if (selected)
    {
        if (options.Length < 5)
        {
            throw new FormatException("Expected --mmc3-banks first-prg count-prg first-chr count-chr.");
        }
        var selection = new Mmc3Selection(int.Parse(options[1]), int.Parse(options[2]), int.Parse(options[3]), int.Parse(options[4]));
        image = selection.Extract(image);
        options = options[5..];
    }
    var cartridge = NromCartridge.FromINes(image);
    Console.WriteLine($"NES Dendy | {DendyConsole.CyclesPerFrame} CPU cycles/frame | {DendyConsole.FirstFrameCycles} first frame");
    Dictionary<string, string>? names = null;
    if (options is ["--names", var pathToNames, ..])
    {
        names = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(pathToNames))
            ?? throw new InvalidDataException("Expected a JSON object with decision and field names.");
        options = options[2..];
    }
    var ramTraces = new List<Replay>();
    var movementTraces = new List<Replay>();
    while (options is [var option, ..] && option is "--ram-trace" or "--movement-trace")
    {
        if (options.Length < 3)
        {
            throw new FormatException($"Expected {option} FRAMES FILE before --trace FRAMES.");
        }
        var traces = option switch
        {
            "--ram-trace" => ramTraces,
            _ => movementTraces
        };
        traces.Add(Replay.Parse(options[1], ["--input", options[2]]));
        options = options[3..];
    }
    if (ramTraces.Count + movementTraces.Count > 0 && options is not ["--trace", _, ..])
    {
        throw new FormatException("Additional traces require --trace FRAMES.");
    }
    int? probeFrame = null;
    if (options is ["--trace", _, "--probe-frame", var start, ..])
    {
        probeFrame = int.Parse(start);
        options = [.. options[..2], .. options[4..]];
    }
    var full = args is [_, _, "--full"];
    Dictionary<string, string> CompileSources()
    {
        if (full)
        {
            Console.WriteLine($"Compiling {cartridge.ProgramRom.Length} PRG offsets with live RAM execution");
            return new Dictionary<string, string>
            {
                ["RecompiledProgram.cs"] = new NesPipeline().CompileFullGame(cartridge),
                ["editing.txt"] = """
                    This project binds each PRG byte offset to a generated C# method and its operand.
                    Read RecompiledProgram.cs for the method table and StepLive for RAM and bank boundaries.
                    Run command.play.sh or command.play.ps1 with the original image saved as rom.nes.
                    Use --trace in a separate output folder for trace-specific maps and gameplay rules.
                    See resources/graphics.txt for graphics and palette edits.
                    """
            };
        }
        Replay? replay = options switch
        {
            ["--trace", var frames, .. var changes] => Replay.Parse(frames, changes),
            ["--static"] => null,
            [] when cartridge.HasBankedProgram => new Replay(120, []),
            [] => null,
            _ => throw new FormatException("Expected --trace frames [frame=buttons ...] or --static.")
        };
        var compilation = new NesPipeline().CompileGame(cartridge, entries, forTrace: replay is not null);
        var map = new ExecutionMap(cartridge, compilation.Instructions);
        if (replay is null)
        {
            map.UseStaticEntries();
        }
        else
        {
            Console.WriteLine($"Tracing generated C# for {replay.Frames} Dendy frames");
            var program = new TraceCompiler().Compile(cartridge, compilation.Instructions);
            map.Run(program, replay.Frames, replay.Changes, replay.Second, probeFrame, replay.Keyboard, replay.Resets);
            foreach (var additional in ramTraces)
            {
                Console.WriteLine($"Tracing RAM copies for {additional.Frames} Dendy frames");
                map.RunRamTrace(program, additional.Frames, additional.Changes, additional.Second, additional.Keyboard, additional.Resets);
            }
            foreach (var additional in movementTraces)
            {
                Console.WriteLine($"Tracing movement for {additional.Frames} Dendy frames");
                map.RunMovementTrace(program, additional.Frames, additional.Changes, additional.Second, additional.Keyboard, additional.Resets);
            }
            foreach (var failure in map.IncompleteProbes)
            {
                Console.Error.WriteLine($"Input experiment incomplete: {failure}");
            }
        }
        Console.WriteLine($"Generating {map.Visited.Count} instructions in {map.Routines().Count()} routines with {map.Data.Count} data bytes and {compilation.Instructions.Count - map.Visited.Count} fallback candidates in {output}");
        return new ProjectSource().Write(compilation, cartridge, map, names, includeModTemplate: true);
    }

    var files = CompileSources();
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output, ".gitignore"), "*\n");
    if (selected)
    {
        File.WriteAllBytes(Path.Combine(output, "rom.nes"), image);
    }
    new GraphicsResources().Export(Path.Combine(output, "resources"), cartridge);
    Directory.CreateDirectory(Path.Combine(output, "Contracts"));
    File.Copy(typeof(Retro.Modding.Modifier).Assembly.Location, Path.Combine(output, "Contracts", "Retro.Modding.dll"));
    var templates = Path.Combine(AppContext.BaseDirectory, "Templates");
    File.Copy(Path.Combine(templates, "gameplay-mods.txt"), Path.Combine(output, "gameplay-mods.txt"));
    foreach (var file in Directory.EnumerateFiles(templates, "*.cs", SearchOption.AllDirectories))
    {
        if (Path.GetFileName(file) == "VideoTransfer.cs" && !files.ContainsKey("ram-video.tsv"))
        {
            continue;
        }
        var target = Path.Combine(output, Path.GetRelativePath(templates, file));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target);
    }
    foreach (var command in Directory.EnumerateFiles(templates, "command.*"))
    {
        var target = Path.Combine(output, Path.GetFileName(command));
        File.Copy(command, target);
        if (!OperatingSystem.IsWindows() && Path.GetExtension(target) == ".sh")
        {
            File.SetUnixFileMode(target, File.GetUnixFileMode(target) | UnixFileMode.UserExecute);
        }
    }
    File.WriteAllText(Path.Combine(output, "Game.csproj"), """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup>
            <Compile Remove="Facts/**/*.cs;Gameplay/**/*.cs;Contracts/**/*.cs" />
            <Reference Include="Retro.Modding" HintPath="Contracts/Retro.Modding.dll" />
            <None Update="instructions.tsv" CopyToOutputDirectory="PreserveNewest" />
            <None Update="resources/graphics/**/*.png;resources/palettes/*.txt;resources/graphics.txt;resources/index.html;resources/graphics/*.tsv"
                  CopyToPublishDirectory="PreserveNewest" />
          </ItemGroup>
        </Project>
        """);
    File.WriteAllText(Path.Combine(output, "Program.cs"), $$"""
        using NesRecompiler.Host;

        return new GameHost().Run(args, new RecompiledProgram(), "{{cartridge.ImageSha256}}");
        """);
    files.TryAdd("editing.txt", """
        Read map.txt first. It summarizes this Dendy trace. For static projects regenerate
        into an empty folder with --trace FRAMES and input changes to collect runtime evidence.
        Use hexadecimal addresses and PRG offsets. Counts and frame numbers are decimal.

        Recovered decisions
          See Contracts/README.txt for typed DLLs and the independent Extra project when available.
          recovery.tsv groups discovery visits by PC and mapped bytes. Compare with --coverage after building.
          Open Rules/README.txt when present. Game.csproj builds the C# under Rules/.
          Use --coverage FILE during recording to list executed rules. Pass --break-rule "NAME"
          on another recording to stop before a rule. Use its exact Rule column, including spaces.
          Breakpoints and write watches show edit= for instructions with a rule.
          Back up any rule before editing it. Rebuild after changes or after undo.
          For a separate DLL, see Gameplay/README.txt when available. Decisions.cs is explanatory.
          Copy Gameplay/ to a new sibling for your mod and edit Rule.cs there.
          If movement.tsv exists, compare proposals and stores for one slot, then find
          its later uploads in drawing.tsv. A slot can be reused. Read Views.cs at
          the hook and confirm input responses on a second replay before naming roles.
          The game excludes Gameplay/ from its build. See decisions.tsv for live hooks
          and original sources. branches.tsv marks unobserved branch destinations.
          To keep confirmed names, copy names.json outside the project, edit the values
          using distinct PascalCase identifiers, and pass --names FILE before --trace
          on regeneration with the same image. Keep the original keys. Review your
          separate mod before porting its edits. Recovery covers selected patterns only.

        Find an edit
          1. Pick a button response in input.tsv or a coordinate in sprites.tsv.
             A difference can be indirect. Check the frame, slot and source at another moment.
          2. Look up the RAM byte in fields.tsv. WritersPRG and ReadersPRG give offset:count.
             Indexed and indirect accesses use the effective address. Interrupt pushes are
             labeled interrupt. Data reads exclude dummy reads. RMW records both writes.
          3. Match PRG in instructions.tsv. Source gives file:line as generated.
             After edits, use Method and the case label. See routines.tsv for roles.
             objects.tsv lists regularly spaced fields touched in observed backward loops.
             relations.tsv counts shrinking byte distances and equality coincidences.
             phases.tsv lists changes in executed methods and coincident state changes.
             Treat these patterns as candidates. Unseen paths can behave differently.

        From this directory, build with dotnet build Game.csproj -c Release.
        Use dotnet bin/Release/net10.0/Game.dll rom.nes followed by one of these examples.
          --play --input-log pads.txt
          --play --subor --input-log keys.txt
          --record keyboard 480 1=00,00,- 180=00,00,F2 195=00,00,-
          --record before 200 --input pads.txt --no-mods
          --record watch 200 --input pads.txt --frames 50-60 --watch-write 0311
          --record stop 200 --input pads.txt --frames 50-60 --break 00049 --ram 0300-0311
          --record first 200 --input pads.txt --save-state 100 checkpoint.txt
          --record rest 200 --load-state checkpoint.txt 140=80 150=00
        Substitute your image, final frame and addresses. Input lines are frame=P1 or
        frame=P1,P2 in hex button masks. Pass --input pads.txt to --trace FRAMES too.
        Press F11 for a soft reset. A separate frame=reset line resets after that
        frame and keeps the current input. It can share a frame with a pad change.
        For a Subor keyboard use frame=P1,P2,F2+C for simultaneous keys or
        frame=P1,P2,- to release all keys. Omitting the third field disconnects it.
        --play --subor redirects the keyboard to the base nine rows, including F1-F8.
        Physical gamepads still work. Use Pause to pause, F10 for sound and F12 to quit.
        Use --trace FRAMES --probe-frame N to add each P1 button from N in separate runs.
        Repeat --ram-trace FRAMES FILE before --trace for other paths that load code into RAM.
        Each starts from power-on. ram-code.tsv shows primary visits, ram-traces.tsv counts
        additional visits by trace number in command order. These paths only add RAM copies.
        Repeat --movement-trace FRAMES FILE before --trace to reach another movement boundary.
        For movement, each cold boot must show the entire routine. Only callers shared
        with the main trace can be linked. See movement-traces.tsv for additional visits.
        The same option can prove the busy exit of a two-slot action. Both traces must
        match throughout the routine. See action-traces.tsv for the additional visits.
        Action callers and recovery.tsv counts come from the main trace.
        By default probes start at the first of the last 60 frames if P1 was read.
        --frames N or --frames N-M limits debug output and breaks. --ram dumps at
        the recorded boundary or just before a breakpoint. --watch-write keeps running.
        A checkpoint stores cartridge identity and the input prefix. Load replays that
        prefix from power-on. Use the same code, resources and deterministic mods.
        Supply only later changes with absolute frame numbers. Battery saves used by
        --play are separate. Recordings and traces start without that persistent save.

        Traced projects include Facts/GameFacts.cs. Run the recorded checks with
          dotnet run -c Release --project Facts -- rom.nes
        Append bin/Release/net10.0 to include approved DLLs there. A changed fact
        exits with code 1. Compare the same inputs after undo. Patterns and checks
        cover this trace only. Inspect the detailed TSV rows before assigning meaning.

        Open resources/index.html to find sprites and backgrounds. See resources/graphics.txt.
        Run command.play.sh or command.play.ps1 after saving changes.
        See gameplay-mods.txt for trusted DLLs, RAM, controller and instruction hooks.

        Recompiled/Reset.cs starts at reset. Interrupts.cs holds observed interrupt entries.
        Routines/Bank_XX groups low-level methods by the physical bank of their entry.
        Names give hexadecimal PRG offset and CPU address. Follow Address_Routine references
        and transfers.tsv to calls. Check instructions.tsv for PC and each physical byte.
        A method handles one instruction per Step. Keep the dispatcher and cycle order intact.
        Unresolved/ and unresolved.tsv preserve other candidates, including possible data.

        Data/Ram.cs names addresses. Data/Rom_XX.cs holds bytes read as data in the trace.
        Use tables.tsv to look up offsets and readers. Edit values in place and keep each
        table length unchanged. Fetch checks always use the unmodified cartridge.
        To change an immediate operand, keep its original literal and add replacement.
        For example, machine.LoadAccumulatorImmediate(0x03, replacement: 0x05);
        LoadXImmediate and machine.Immediate accept the same named argument.
        Remove the argument to undo. Keep a private backup of edited files.
        """);
    foreach (var (relative, content) in files)
    {
        var path = Path.Combine(output, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content + Environment.NewLine);
    }
    Console.WriteLine($"Image SHA-256 {cartridge.ImageSha256}");
    return 0;
}
catch (Exception error) when (error is System.Text.Json.JsonException or IOException or InvalidDataException or NotSupportedException
    or FormatException or OverflowException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
