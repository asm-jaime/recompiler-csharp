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

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: nes-recompile image.nes output-directory [hex-entry ...] [--mmc3-banks first-prg count-prg first-chr count-chr] [--trace frames [frame=buttons ...] | --static]");
    return 2;
}

try
{
    var output = Path.GetFullPath(args[1]);
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    {
        throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {output}");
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
    Replay? replay = options switch
    {
        ["--trace", var frames, .. var changes] => Replay.Parse(frames, changes),
        ["--static"] => null,
        [] when cartridge.UsesMmc3 => new Replay(120, []),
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
        map.Run(new TraceCompiler().Compile(compilation.Source), replay.Frames, replay.Changes);
    }
    var files = new ProjectSource().Write(compilation, cartridge, map);
    Directory.CreateDirectory(output);
    File.WriteAllText(Path.Combine(output, ".gitignore"), "*\n");
    if (selected)
    {
        File.WriteAllBytes(Path.Combine(output, "rom.nes"), image);
    }
    new GraphicsResources().Export(Path.Combine(output, "resources"), cartridge);
    var templates = Path.Combine(AppContext.BaseDirectory, "Templates");
    File.Copy(Path.Combine(templates, "gameplay-mods.txt"), Path.Combine(output, "gameplay-mods.txt"));
    foreach (var file in Directory.EnumerateFiles(templates, "*.cs", SearchOption.AllDirectories))
    {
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
            <None Update="resources/graphics/**/*.png;resources/palettes/*.txt;resources/graphics.txt;resources/index.html;resources/graphics/*.tsv"
                  CopyToPublishDirectory="PreserveNewest" />
          </ItemGroup>
        </Project>
        """);
    File.WriteAllText(Path.Combine(output, "Program.cs"), $$"""
        using NesRecompiler.Host;

        return new GameHost().Run(args, new RecompiledProgram(), "{{cartridge.ImageSha256}}");
        """);
    File.WriteAllText(Path.Combine(output, "editing.txt"), """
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
        """ + Environment.NewLine);
    foreach (var (relative, content) in files)
    {
        var path = Path.Combine(output, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content + Environment.NewLine);
    }
    Console.WriteLine($"Generated {map.Visited.Count} instructions in {map.Routines().Count()} routines with {map.Data.Count} data bytes and {compilation.Instructions.Count - map.Visited.Count} fallback candidates in {output}");
    Console.WriteLine($"Image SHA-256 {cartridge.ImageSha256}");
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
    or FormatException or OverflowException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
