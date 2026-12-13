using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

public sealed class GameHost
{
    public int Run(string[] args, IRecompiledProgram program)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Supply the original .nes image and optionally --record directory frames [frame=buttons ...].");
            return 2;
        }
        try
        {
            var cartridge = NromCartridge.FromINes(File.ReadAllBytes(args[0]));
            var console = DendyConsole.PowerOn(cartridge);
            if (args.Length >= 4 && args[1] == "--record")
            {
                var script = args.Skip(4).Select(item => item.Split('='))
                    .ToDictionary(pair => int.Parse(pair[0]), pair => Convert.ToByte(pair[1], 16));
                Record(console, program, args[2], int.Parse(args[3]), script);
            }
            else
            {
                console.RunFrame(program);
            }
            Console.WriteLine($"Dendy frame={console.Frame} PC={console.Cpu.ProgramCounter:X4} cycles={console.Cycles} RAM[2]={console.Peek(2):X2}");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
            or InvalidOperationException or UnauthorizedAccessException or FormatException or OverflowException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private void Record(DendyConsole console, IRecompiledProgram program, string directory, int frames, Dictionary<int, byte> script)
    {
        Directory.CreateDirectory(directory);
        using var memory = File.Create(Path.Combine(directory, "ram.bin"));
        using var pixels = File.Create(Path.Combine(directory, "pixels.bin"));
        using var events = File.CreateText(Path.Combine(directory, "events.log"));
        using var states = File.CreateText(Path.Combine(directory, "frames.log"));
        console.Cpu.BusAccessed += access =>
        {
            var address = access.Address;
            if ((address >= 0x2000 && address <= 0x4017 &&
                (address != 0x2002 || (access.Value & 0x80) != 0)) || address == 0xFFFA)
            {
                events.WriteLine($"{console.Cycles} {access.Kind} {address:X4} {access.Value:X2}");
            }
        };
        var work = new byte[2048];
        for (var frame = 1; frame <= frames; frame++)
        {
            if (script.TryGetValue(frame, out var buttons))
            {
                console.PlayerOne = buttons;
            }
            console.RunFrame(program);
            pixels.Write(console.Pixels);
            for (ushort index = 0; index < work.Length; index++)
            {
                work[index] = console.Peek(index);
            }
            memory.Write(work);
            var cpu = console.Cpu.State;
            states.WriteLine($"{frame} {console.Cycles} {cpu.ProgramCounter:X4} {cpu.Accumulator:X2} {cpu.X:X2} {cpu.Y:X2} {cpu.StackPointer:X2} {console.PlayerOne:X2}");
        }
    }
}
