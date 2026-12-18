using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class GameHost(string? instructionMap = null, CartridgeLayout? layout = null, bool ntsc = false)
{
    public int Run(string[] args, IRecompiledProgram program, string expectedImage)
    {
        var original = args.Contains("--original");
        var mods = !original && !args.Contains("--no-mods");
        args = args.Where(arg => arg is not ("--original" or "--no-mods")).ToArray();
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: Game image.nes [--pack-cartridge OUTPUT | --play [--subor] [frames] [--input-log FILE] | --record directory frames [--input FILE] [frame=buttons ...] [--coverage FILE] [debug options]] [--no-mods | --original]");
            return 2;
        }
        try
        {
            var image = File.ReadAllBytes(args[0]);
            var cartridge = NromCartridge.FromImage(image, layout);
            var console = DendyConsole.PowerOn(cartridge, ntsc);
            console.Cpu.RequireImage(expectedImage);
            if (args is [_, "--pack-cartridge", var destination])
            {
                if (!original)
                {
                    image = new GraphicsResources().Pack(ResourceFolder(), image, layout);
                }
                using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                file.Write(image);
                Console.WriteLine($"Wrote {image.Length} bytes to {destination} with shared CHR only.");
                return 0;
            }
            if (!original)
            {
                if (program is IProgramData data)
                {
                    data.Install(console);
                }
                new GraphicsResources().Load(ResourceFolder(), console, cartridge);
            }
            if (mods)
            {
                new GameMods().Install(AppContext.BaseDirectory, console, program);
            }
            if (args.Length >= 4 && args[1] == "--record")
            {
                var replay = new ReplayDebug(console, program, args[3], args[4..],
                    instructionMap ?? Path.Combine(AppContext.BaseDirectory, "instructions.tsv"));
                Record(console, program, args[2], replay);
            }
            else if (args.Length >= 2 && args[1] == "--play")
            {
                var limit = int.MaxValue;
                var index = 2;
                if (index < args.Length && args[index] == "--subor")
                {
                    console.Keys = SuborKeys.Parse("-");
                    index++;
                }
                if (index < args.Length && args[index] != "--input-log")
                {
                    limit = FrameCount(args[index++]);
                }
                string? log = args[index..] switch
                {
                    [] => null,
                    ["--input-log", var path] => path,
                    _ => throw new FormatException("Expected --play [--subor] [frames] [--input-log FILE].")
                };
                using var output = log switch { null => null, _ => File.CreateText(log) };
                Play(console, program, cartridge, limit, output);
            }
            else if (args.Length == 1)
            {
                console.RunFrame(program);
            }
            else
            {
                throw new FormatException("Expected --play [--subor] [frames] or --record directory frames [frame=buttons ...].");
            }
            Console.WriteLine($"{console.RegionName} frame={console.Frame} PC={console.Cpu.ProgramCounter:X4} cycles={console.Cycles} RAM[2]={console.Peek(2):X2}");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
            or InvalidOperationException or UnauthorizedAccessException or FormatException or OverflowException or ArgumentException or DllNotFoundException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private string ResourceFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var parent = directory; parent is not null; parent = parent.Parent)
        {
            if (parent.Name == "bin" && parent.Parent is { } project &&
                File.Exists(Path.Combine(project.FullName, "Game.csproj")))
            {
                return Path.Combine(project.FullName, "resources");
            }
        }
        return Path.Combine(directory.FullName, "resources");
    }

    private int FrameCount(string value)
    {
        if (!int.TryParse(value, out var count) || count <= 0)
        {
            throw new FormatException("Frame count must be positive.");
        }
        return count;
    }

    private void Play(DendyConsole console, IRecompiledProgram program, NromCartridge cartridge, int limit, TextWriter? output)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify),
            "NesRecompiler", "saves");
        var save = Path.Combine(directory, cartridge.ImageSha256 + ".sav");
        if (cartridge.BatteryBacked && File.Exists(save))
        {
            var data = File.ReadAllBytes(save);
            if (data.Length != console.ProgramRam.Length)
            {
                throw new InvalidDataException($"Unexpected save size in {save}");
            }
            data.CopyTo(console.ProgramRam, 0);
        }
        using var window = new GameWindow();
        window.Play(console, program, limit, output);
        if (cartridge.BatteryBacked)
        {
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, Path.GetRandomFileName());
            File.WriteAllBytes(temporary, console.ProgramRam);
            File.Move(temporary, save, true);
        }
    }

    private void Record(DendyConsole console, IRecompiledProgram program, string directory, ReplayDebug replay)
    {
        byte held = 0;
        byte second = 0;
        void SetButtons(int number)
        {
            console.ResetPressed = replay.Input.Resets.Contains(number);
            if (replay.Input.Changes.TryGetValue(number, out var buttons))
            {
                held = buttons;
                second = replay.Input.Second[number];
                console.Keys = replay.Input.Keyboard.GetValueOrDefault(number);
            }
            console.PlayerOne = held;
            console.PlayerTwo = second;
        }
        for (var frame = 1; frame <= replay.ResumeFrame; frame++)
        {
            SetButtons(frame);
            console.RunFrame(program);
        }
        if (replay.Coverage is { } coverage)
        {
            console.Cpu.RuleCompleted += coverage.Observe;
        }
        Directory.CreateDirectory(directory);
        using var audio = File.Create(Path.Combine(directory, "audio.pcm"));
        using var memory = File.Create(Path.Combine(directory, "ram.bin"));
        using var pixels = File.Create(Path.Combine(directory, "pixels.bin"));
        using var events = File.CreateText(Path.Combine(directory, "events.log"));
        using var states = File.CreateText(Path.Combine(directory, "frames.log"));
        var work = new byte[2048];
        console.Cpu.BusAccessed += access =>
        {
            if (console.Cycles == console.LastFrameCycle)
            {
                for (ushort index = 0; index < work.Length; index++)
                {
                    work[index] = console.Peek(index);
                }
                memory.Write(work);
                replay.DumpAtBoundary();
            }
            var address = access.Address;
            if ((address >= 0x2000 && address <= 0x4017 &&
                (address != 0x2002 || (access.Value & 0x80) != 0)) || address == 0xFFFA ||
                    (address >= 0x8000 && access.Kind == BusAccessKind.Write))
            {
                events.WriteLine($"{console.Cycles} {access.Kind} {address:X4} {access.Value:X2}");
            }
        };
        for (var frame = replay.ResumeFrame + 1; frame <= replay.Input.Frames; frame++)
        {
            SetButtons(frame);
            replay.Run(frame);
            if (replay.Stopped)
            {
                break;
            }
            audio.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(console.Samples));
            pixels.Write(console.Pixels);
            var cpu = console.Cpu.State;
            states.WriteLine($"{frame} {console.Cycles} {cpu.ProgramCounter:X4} {cpu.Accumulator:X2} {cpu.X:X2} {cpu.Y:X2} {cpu.StackPointer:X2} {console.PlayerOne:X2}");
        }
        replay.Coverage?.Write();
    }
}
