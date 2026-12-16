using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BizHawk.Emulation.Common;
using BizHawk.Emulation.Cores.Nintendo.NES;

public sealed class CartridgeProbe : IController
{
    private readonly string[] buttons =
    {
        "P1 A", "P1 B", "P1 Select", "P1 Start", "P1 Up", "P1 Down", "P1 Left", "P1 Right",
        "P2 A", "P2 B", "P2 Select", "P2 Start", "P2 Up", "P2 Down", "P2 Left", "P2 Right"
    };
    private int held;

    public CartridgeProbe(byte initialButtons = 0)
    {
        held = initialButtons;
    }

    public ControllerDefinition Definition { get; private set; }

    public static void Main(string[] args)
    {
        Database.InitializeDatabase(args[0], args[1], true);
        BootGodDb.Initialize(args[0]);
        new CartridgeProbe().Record(File.ReadAllBytes(args[2]), args[3], int.Parse(args[4]), args.Skip(5));
    }

    internal void Record(byte[] image, string directory, int frames, IEnumerable<string> input)
    {
        var profile = new CartridgeProfile();
        var expectedBoard = profile.Board(image);
        var script = input.Select(arg => arg.Split('=')).ToDictionary(parts => int.Parse(parts[0]), parts => profile.Buttons(parts[1]));
        var settings = new NES.NESSyncSettings
        {
            RegionOverride = NES.NESSyncSettings.Region.Dendy,
            InitialWRamStatePattern = new byte[] { 0 }
        };
        settings.Controls.NesLeftPort = "ControllerNES";
        settings.Controls.NesRightPort = "ControllerNES";
        var palette = new byte[512, 3];
        for (var row = 0; row < 512; row++)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                palette[row, channel] = (byte)(row & 63);
            }
        }
        var display = new NES.NESSettings(palette)
        {
            NTSC_TopLine = 0, NTSC_BottomLine = 239, PAL_TopLine = 0, PAL_BottomLine = 239,
            ClipLeftAndRight = false, DispBackground = true, DispSprites = true
        };
        Directory.CreateDirectory(directory);
        var communication = new CoreComm(Console.WriteLine, (message, duration) => Console.WriteLine(message), new DendyProbe(), 0, null);
        using (var core = new NES(communication, new GameInfo(), image, display, settings))
        using (var audio = new BinaryWriter(File.Create(Path.Combine(directory, "stereo.pcm"))))
        using (var counts = File.CreateText(Path.Combine(directory, "samples.txt")))
        using (var memory = File.Create(Path.Combine(directory, "ram.bin")))
        using (var pixels = File.Create(Path.Combine(directory, "pixels.bin")))
        using (var events = File.CreateText(Path.Combine(directory, "events.log")))
        using (var states = File.CreateText(Path.Combine(directory, "frames.log")))
        {
            var ram = core.ServiceProvider.GetService<IMemoryDomains>()["RAM"];
            var video = core.ServiceProvider.GetService<IVideoProvider>();
            var sound = core.ServiceProvider.GetService<ISoundProvider>();
            Definition = core.ControllerDefinition;
            Console.WriteLine(string.Join(" ", Definition.BoolButtons));
            if (!buttons.All(Definition.BoolButtons.Contains))
            {
                throw new InvalidOperationException("Expected two connected NES controllers.");
            }
            if (core.Region != DisplayType.Dendy || core.BoardName != expectedBoard ||
                video.BufferWidth != 256 || video.BufferHeight != 240)
            {
                throw new InvalidOperationException($"Unexpected profile {core.Region} {core.BoardName} {video.BufferWidth}x{video.BufferHeight}");
            }
            foreach (var kind in new[] { MemoryCallbackType.Read, MemoryCallbackType.Write })
            {
                core.MemoryCallbacks.Add(new MemoryCallback("System Bus", kind, "io", (address, value, flags) =>
                {
                    if ((address >= 0x2000 && address <= 0x4017 &&
                        (address != 0x2002 || (value & 0x80) != 0)) || address == 0xFFFA ||
                        (address >= 0x8000 && kind == MemoryCallbackType.Write))
                    {
                        events.WriteLine($"{core.TotalExecutedCycles} {kind} {address:X4} {value:X2}");
                    }
                    return null;
                }, null, null));
            }
            var screen = new byte[256 * 240];
            var work = new byte[2048];
            for (var frame = 1; frame <= frames; frame++)
            {
                if (script.TryGetValue(frame, out var next))
                {
                    held = next.First | (next.Second << 8);
                }
                core.FrameAdvance(this, true, true);
                short[] samples;
                int pairs;
                sound.GetSamplesSync(out samples, out pairs);
                counts.WriteLine(pairs);
                for (var sample = 0; sample < pairs * 2; sample++)
                {
                    audio.Write(samples[sample]);
                }
                var buffer = video.GetVideoBuffer();
                for (var index = 0; index < screen.Length; index++)
                {
                    screen[index] = (byte)buffer[index];
                }
                pixels.Write(screen, 0, screen.Length);
                for (var index = 0; index < work.Length; index++)
                {
                    work[index] = ram.PeekByte(index);
                }
                memory.Write(work, 0, work.Length);
                var registers = core.GetCpuFlagsAndRegisters();
                states.WriteLine($"{frame} {core.TotalExecutedCycles} {registers["PC"].Value:X4} {registers["A"].Value:X2} {registers["X"].Value:X2} {registers["Y"].Value:X2} {registers["S"].Value:X2} {(byte)held:X2}");
            }
        }
    }

    public bool IsPressed(string button)
    {
        var index = Array.IndexOf(buttons, button);
        return index >= 0 && (held & (1 << index)) != 0;
    }

    public int AxisValue(string name) => 0;
    public void SetHapticChannelStrength(string name, int strength) { }
    public IReadOnlyCollection<(string, int)> GetHapticsSnapshot() => Array.Empty<(string, int)>();
}
