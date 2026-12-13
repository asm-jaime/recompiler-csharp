using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class GameHost
{
    public int Run(string[] args, IRecompiledProgram program, string expectedImage)
    {
        var original = args.Contains("--original");
        var mods = !original && !args.Contains("--no-mods");
        args = args.Where(arg => arg is not ("--original" or "--no-mods")).ToArray();
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Usage: Game image.nes [--play [frames] | --record directory frames [frame=buttons ...]] [--no-mods | --original]");
            return 2;
        }
        try
        {
            var cartridge = NromCartridge.FromINes(File.ReadAllBytes(args[0]));
            var console = DendyConsole.PowerOn(cartridge);
            console.Cpu.RequireImage(expectedImage);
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
                new GameMods().Install(AppContext.BaseDirectory, console);
            }
            if (args.Length >= 4 && args[1] == "--record")
            {
                var replay = Replay.Parse(args[3], args.Skip(4));
                Record(console, program, args[2], replay.Frames, replay.Changes);
            }
            else if (args.Length is 2 or 3 && args[1] == "--play")
            {
                var limit = int.MaxValue;
                if (args.Length == 3)
                {
                    limit = FrameCount(args[2]);
                }
                Play(console, program, cartridge, limit);
            }
            else if (args.Length == 1)
            {
                console.RunFrame(program);
            }
            else
            {
                throw new FormatException("Expected --play [frames] or --record directory frames [frame=buttons ...].");
            }
            Console.WriteLine($"Dendy frame={console.Frame} PC={console.Cpu.ProgramCounter:X4} cycles={console.Cycles} RAM[2]={console.Peek(2):X2}");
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

    private void Play(DendyConsole console, IRecompiledProgram program, NromCartridge cartridge, int limit)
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
        window.Play(console, program, limit);
        if (cartridge.BatteryBacked)
        {
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, Path.GetRandomFileName());
            File.WriteAllBytes(temporary, console.ProgramRam);
            File.Move(temporary, save, true);
        }
    }

    private void Record(DendyConsole console, IRecompiledProgram program, string directory, int frames, Dictionary<int, byte> script)
    {
        Directory.CreateDirectory(directory);
        using var audio = File.Create(Path.Combine(directory, "audio.pcm"));
        using var memory = File.Create(Path.Combine(directory, "ram.bin"));
        using var pixels = File.Create(Path.Combine(directory, "pixels.bin"));
        using var events = File.CreateText(Path.Combine(directory, "events.log"));
        using var states = File.CreateText(Path.Combine(directory, "frames.log"));
        var work = new byte[2048];
        var boundary = (long)DendyConsole.FirstFrameCycles;
        console.Cpu.BusAccessed += access =>
        {
            if (console.Cycles == boundary)
            {
                for (ushort index = 0; index < work.Length; index++)
                {
                    work[index] = console.Peek(index);
                }
                memory.Write(work);
                boundary += DendyConsole.CyclesPerFrame;
            }
            var address = access.Address;
            if ((address >= 0x2000 && address <= 0x4017 &&
                (address != 0x2002 || (access.Value & 0x80) != 0)) || address == 0xFFFA ||
                    (address >= 0x8000 && access.Kind == BusAccessKind.Write))
            {
                events.WriteLine($"{console.Cycles} {access.Kind} {address:X4} {access.Value:X2}");
            }
        };
        byte held = 0;
        for (var frame = 1; frame <= frames; frame++)
        {
            if (script.TryGetValue(frame, out var buttons))
            {
                held = buttons;
            }
            console.PlayerOne = held;
            console.PlayerTwo = 0;
            console.RunFrame(program);
            audio.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(console.Samples));
            pixels.Write(console.Pixels);
            var cpu = console.Cpu.State;
            states.WriteLine($"{frame} {console.Cycles} {cpu.ProgramCounter:X4} {cpu.Accumulator:X2} {cpu.X:X2} {cpu.Y:X2} {cpu.StackPointer:X2} {console.PlayerOne:X2}");
        }
    }
}
