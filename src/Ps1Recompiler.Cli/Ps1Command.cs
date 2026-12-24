using System.Diagnostics;
using Ps1Recompiler.Discovery;
using Ps1Recompiler.Host;
using Ps1Recompiler.Runtime;
using Ps1Recompiler.Runtime.Disc;

namespace Ps1Recompiler.Cli;

public sealed class Ps1Command
{
    private const int DefaultTrace = 3000;
    private const string Usage = """
        ps1-recompile DISC OUTPUT_FOLDER [--trace FRAMES] [--input FILE] [--bios FILE]
          read a CHD, BIN, CUE or ISO image and write a C# project
          --trace  play this many frames first to find programs the game loads
                   from the disc (default 3000, 0 turns it off)
          --input  buttons for the trace, lines of FRAME[-LAST] BUTTON ...
        ps1-recompile list DISC
          list the files on the disc
        ps1-recompile extract DISC FILE OUTPUT_FILE
          copy one file from the disc
        """;

    public int Run(string[] arguments)
    {
        try
        {
            switch (arguments)
            {
                case ["--help"]:
                    Console.WriteLine(Usage);
                    return 0;
                case ["list", var image]:
                    using (var disc = new DiscImageFactory().Open(image))
                    {
                        foreach (var file in new DiscFiles(disc).Files)
                        {
                            Console.WriteLine($"{file.Sector,8} {file.Length,10} {file.Path}");
                        }
                    }

                    return 0;
                case ["extract", var image, var name, var output]:
                    using (var disc = new DiscImageFactory().Open(image))
                    {
                        var files = new DiscFiles(disc);
                        var file = files.Find(name) ?? throw new InvalidDataException($"The disc has no file named {name}.");
                        File.WriteAllBytes(output, files.Read(file));
                    }

                    return 0;
                case [var image, var output, .. var options] when !image.StartsWith('-') && !output.StartsWith('-'):
                    Recompile(image, output, options);
                    return 0;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine(failure.Message);
            return 2;
        }
    }

    private void Recompile(string image, string output, string[] options)
    {
        var frames = DefaultTrace;
        string? bios = null;
        var script = new ButtonScript([]);
        for (var index = 0; index < options.Length; index += 2)
        {
            if (index + 1 == options.Length)
            {
                throw new ArgumentException($"{options[index]} needs a value.");
            }

            switch (options[index])
            {
                case "--trace":
                    frames = int.Parse(options[index + 1]);
                    break;
                case "--input":
                    script = new ButtonScript(File.ReadLines(options[index + 1]));
                    break;
                case "--bios":
                    bios = options[index + 1];
                    break;
                default:
                    throw new ArgumentException($"Unknown option {options[index]}.\n{Usage}");
            }
        }

        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {output}");
        }

        var clock = Stopwatch.StartNew();
        using var disc = new DiscImageFactory().Open(image);
        var project = new Ps1ProjectWriter().Write(disc, Path.GetFileNameWithoutExtension(image), output, Support(), Trace);
        Console.WriteLine($"{project.BootPath}: {project.Programs} programs, {project.Functions} functions, {project.Loops} loops, {project.Fields} fields, {project.Rules} editable amounts, {project.Files} files ({clock.Elapsed.TotalSeconds:F1} s)");
        Console.WriteLine($"traced {frames} frames for code loaded from the disc");
        Console.WriteLine($"read: {Path.Combine(output, "map.txt")}");
        Console.WriteLine($"play: dotnet run -c Release --project \"{output}\" -- \"{Path.GetFullPath(image)}\" --play");

        void Trace(string bootPath, LoadedCodeTrace loaded)
        {
            var locator = new BiosLocator();
            var region = locator.Region(bootPath);
            var console = new Ps1Console(locator.Load(bios, region).Contents, disc, region);
            loaded.Run(console, frames, current => current.Pad.Pressed = script.At(current.Frame));
        }
    }

    private Dictionary<string, byte[]> Support()
    {
        var assembly = typeof(Ps1Command).Assembly;
        var files = new Dictionary<string, byte[]>();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var contents = new byte[stream.Length];
            stream.ReadExactly(contents);
            files.Add(name.Replace('\\', '/'), contents);
        }

        return files;
    }
}
