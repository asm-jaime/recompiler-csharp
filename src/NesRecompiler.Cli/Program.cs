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
        nes-recompile [--target nes] IMAGE OUT --full [--database NES20DB.xml]
        Supported multicarts produce a numbered project with rom.nes for each game.
        Use matching NES 2.0 database metadata without changing the input image.
        Compile every PRG offset and generate live instruction handling for RAM and split operands.
        nes-recompile IMAGE OUT --split-camerica GROUP[@RESET] ...
        Write numbered mapper 71 images from verified 256 KiB PRG groups in menu order.
        Groups start at zero. Supply a four-digit hex reset only for a verified direct entry.
        Repeat --ram-trace before --trace to discover additional copied RAM code from separate cold boots.
        Repeat --movement-trace before --trace to find complete movement and slot action paths on separate cold boots.
        nes-recompile [--target genesis] IMAGE OUT [NAME]
        nes-recompile --target genesis --help
        nes-recompile [--target ps1] DISC OUT
        nes-recompile --target ps1 --help
        Detect iNES and SEGA headers and CHD, BIN, CUE or ISO discs automatically. Specify the target for ambiguous images.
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
    switch (selectedTarget.Target)
    {
        case RecompileTarget.Genesis:
            return new GenesisRecompiler.Cli.GenesisCommand().Run(args);
        case RecompileTarget.Ps1:
            return new Ps1Recompiler.Cli.Ps1Command().Run(args);
    }
    var output = Path.GetFullPath(args[1]);
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    {
        throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {output}");
    }

    if (args is [_, _, "--split-camerica", .. var slots])
    {
        var selectedGames = new CamericaSplit().Extract(File.ReadAllBytes(args[0]), slots);
        Directory.CreateDirectory(output);
        for (var index = 0; index < selectedGames.Length; index++)
        {
            var path = Path.Combine(output, $"{index + 1:D2}.nes");
            using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
            stream.Write(selectedGames[index]);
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
    CartridgeLayout? layout = null;
    var full = args is [_, _, "--full"] or [_, _, "--full", "--database", _];
    if (args is [_, _, "--full", "--database", var databaseFile])
    {
        using var xml = File.OpenRead(databaseFile);
        layout = new CartridgeDatabase(xml).Find(image);
        Console.WriteLine(layout switch
        {
            null => "No exact database match, reading the image header.",
            _ => $"Database match for mapper {layout.Mapper}.{layout.Submapper}"
        });
    }
    byte[][] games = [];
    if (full || args.Length == 2)
    {
        var split = new CartridgeSplitter().Inspect(image, layout);
        games = split.Games;
        if (games.Length > 0)
        {
            if (split.FromController)
            {
                Console.WriteLine($"Controller menu, {split.Handoffs} handovers in {split.Frames} frames");
            }
            else
            {
                Console.WriteLine($"Fallback cartridge extraction. {split.Reason}");
            }
            full = true;
        }
    }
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
    Dictionary<string, string> CompileSources(NromCartridge cartridge)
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
                    Builds use Contracts/NesRecompiler.Runtime.dll. For runtime edits, build with
                    -p:BuildRuntimeFromSource=true or remove that DLL to compile the Runtime directory.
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

    var ntsc = full && new NesPipeline().UsesNtsc(image, layout);
    var project = new GameProject(full, ntsc);
    if (games.Length > 0)
    {
        Console.WriteLine($"Split into {games.Length} games");
        for (var index = 0; index < games.Length; index++)
        {
            var game = games[index];
            var destination = Path.Combine(output, $"{index + 1:D2}");
            var card = NromCartridge.FromINes(game);
            Console.WriteLine($"Slot {index + 1} | Mapper {card.MapperNumber}");
            project.Write(destination, game, card, null, CompileSources(card));
        }
    }
    else
    {
        var cartridge = NromCartridge.FromImage(image, layout);
        if (ntsc)
        {
            Console.WriteLine($"NES NTSC | 29780-29781 CPU cycles/frame | {DendyConsole.FirstFrameCycles} first frame");
        }
        else
        {
            Console.WriteLine($"NES Dendy | {DendyConsole.CyclesPerFrame} CPU cycles/frame | {DendyConsole.FirstFrameCycles} first frame");
        }
        byte[]? selectedImage = null;
        if (selected)
        {
            selectedImage = image;
        }
        project.Write(output, selectedImage, cartridge, layout, CompileSources(cartridge));
    }
    return 0;
}
catch (Exception error) when (error is System.Text.Json.JsonException or IOException or InvalidDataException or NotSupportedException
    or FormatException or OverflowException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
