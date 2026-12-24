using System.Diagnostics;
using System.Reflection;
using Ps1Recompiler.Runtime;
using Ps1Recompiler.Runtime.Disc;
using Ps1Recompiler.Runtime.Hardware;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler.Host;

public sealed class GameHost(string title, string bootPath, IRecompiledProgram program, string image = "")
{
    public int Main(string[] arguments)
    {
        try
        {
            Run(GameOptions.Parse(arguments));
            return 0;
        }
        catch (Exception failure) when (failure is ArgumentException or IOException or InvalidDataException or NotSupportedException or FormatException)
        {
            Console.Error.WriteLine(failure.Message);
            return 2;
        }
    }

    private void Run(GameOptions options)
    {
        using var disc = Open(options);
        var found = new DiscFiles(disc).BootPath();
        if (!found.Equals(bootPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"This project was made for {bootPath} and the disc starts {found}.");
        }

        var locator = new BiosLocator();
        var region = locator.Region(bootPath);
        var bios = locator.Load(options.Bios, region);
        Console.WriteLine($"BIOS {bios.Name}");
        var cardPath = options.Card;
        if (options.Play)
        {
            cardPath ??= Path.Combine(AppContext.BaseDirectory, $"{Path.GetFileName(bootPath)}.mcd");
        }

        byte[]? contents = null;
        if (File.Exists(cardPath))
        {
            contents = File.ReadAllBytes(cardPath);
        }

        var console = new Ps1Console(bios.Contents, disc, region, program, contents);
        if (!options.NoMods)
        {
            foreach (var name in new ModLoader(Assembly.GetEntryAssembly()!).Install(console, Path.Combine(AppContext.BaseDirectory, "mods"), options.Mod))
            {
                Console.WriteLine($"Mod {name}");
            }

            var amounts = program.AmountTargets.ToDictionary(target => target, _ => Retro.Modding.Capability.Amount);
            program.BindAmounts(new Retro.Modding.ModLoader().Load(AppContext.BaseDirectory, image, amounts).Amount);
        }

        if (options.Console)
        {
            console.Console = text => Console.WriteLine($"[{console.Frame}] {text}");
        }

        if (options.Play)
        {
            Play(console, cardPath);
        }
        else
        {
            Replay(console, options);
        }

        SaveCard(console, cardPath);
    }

    private IDiscImage Open(GameOptions options)
    {
        var disc = new DiscImageFactory().Open(options.Disc);
        if (options.Files is null)
        {
            return disc;
        }

        var replaced = new DiscWithReplacements(disc, options.Files);
        Console.WriteLine($"Replaced {string.Join(", ", replaced.Replaced)}");
        return replaced;
    }

    private void Play(Ps1Console console, string? cardPath)
    {
        using var window = new GameWindow(title);
        var clock = Stopwatch.StartNew();
        var due = 0.0;
        while (window.Poll())
        {
            console.Pad.Pressed = window.Pressed;
            console.RunFrame();
            window.Play(console.Spu.TakeSamples());
            if (window.FastForward && console.Frame % 8 != 0)
            {
                due = clock.Elapsed.TotalSeconds;
                continue;
            }

            window.Show(console.Gpu.Capture());
            if (console.Frame % 300 == 0)
            {
                SaveCard(console, cardPath);
            }

            due += 1 / console.FrameRate;
            var wait = due - clock.Elapsed.TotalSeconds;
            if (wait > 0)
            {
                Thread.Sleep(TimeSpan.FromSeconds(wait));
            }
            else if (wait < -0.1)
            {
                due = clock.Elapsed.TotalSeconds;
            }
        }
    }

    private void Replay(Ps1Console console, GameOptions options)
    {
        var script = new ButtonScript([]);
        if (options.Input is not null)
        {
            script = new ButtonScript(File.ReadLines(options.Input));
        }

        var writer = new PngWriter();
        var clock = Stopwatch.StartNew();
        using var wave = OpenWave(options.Wave);
        while (console.Frame < options.Frames)
        {
            console.Pad.Pressed = script.At(console.Frame);
            console.RunFrame();
            var samples = console.Spu.TakeSamples();
            foreach (var sample in samples)
            {
                wave?.Write(sample);
            }

            if (options.Shots is not null && console.Frame % options.Every == 0)
            {
                writer.Write(console.Gpu.Capture(), Path.Combine(options.Shots, $"{console.Frame:D6}.png"));
            }
        }

        var seconds = clock.Elapsed.TotalSeconds;
        var share = 100.0 * console.DiscBlocksRun / Math.Max(1, console.BlocksRun);
        Console.WriteLine($"{console.Frame} frames in {seconds:F1} s, {console.Frame / seconds:F0} per second, {console.Drive.SectorsRead} sectors, {console.Gpu.Primitives} primitives");
        Console.WriteLine($"{share:F1}% of blocks ran from generated C#, {console.Code.CompiledFromDisc} generated, {console.Code.CompiledOnDemand} compiled on demand");
    }

    private BinaryWriter? OpenWave(string? path)
    {
        if (path is null)
        {
            return null;
        }

        return new BinaryWriter(File.Create(path));
    }

    private void SaveCard(Ps1Console console, string? path)
    {
        if (path is null || !console.Card.Changed)
        {
            return;
        }

        var temporary = path + ".new";
        File.WriteAllBytes(temporary, console.Card.Data.ToArray());
        File.Move(temporary, path, true);
        console.Card.Changed = false;
    }
}
