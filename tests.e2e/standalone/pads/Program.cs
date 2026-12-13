using System.Runtime.InteropServices;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

new ControllerProbe().Run();
new LeftStickProbe().Run();

internal sealed class ControllerProbe : IRecompiledProgram
{
    private const string Library = "libSDL2-2.0.so.0";
    private readonly byte[] expected = [1, 2, 2, 1, 4, 0, 8, 0, 0, 0, 0, 16, 32, 64, 128];
    private DendyConsole console = null!;
    private nint first;
    private int index;
    private int frame = -1;

    public void Run()
    {
        if (SDL_Init(0x2020) < 0 || SDL_NumJoysticks() != 0)
        {
            throw new InvalidOperationException("Run on Linux with SDL dummy video and no physical controllers.");
        }
        var image = new byte[16 + 16384];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 1;
        image[16 + 0x3FFD] = 0x80;
        image[16] = 0x4C;
        image[18] = 0x80;
        console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        using var window = new GameWindow();
        index = SDL_JoystickAttachVirtual(1, 6, 15, 0);
        first = SDL_JoystickOpen(index);
        SDL_JoystickSetVirtualButton(first, 0, 1);
        window.Play(console, this, expected.Length + 2);
        Console.WriteLine("Both virtual controllers, all face buttons, directions and disconnect passed.");
    }

    public void Step(RecompiledMachine cpu)
    {
        if (frame != console.Frame)
        {
            frame = console.Frame;
            if (frame < expected.Length)
            {
                if (console.PlayerOne != expected[frame] || console.PlayerTwo != 0)
                {
                    throw new InvalidOperationException($"SDL button {frame} expected {expected[frame]}, got {console.PlayerOne} and {console.PlayerTwo}.");
                }
                SDL_JoystickSetVirtualButton(first, frame, 0);
                if (frame + 1 < expected.Length)
                {
                    SDL_JoystickSetVirtualButton(first, frame + 1, 1);
                }
                else
                {
                    var second = SDL_JoystickOpen(SDL_JoystickAttachVirtual(1, 6, 15, 0));
                    SDL_JoystickSetVirtualButton(second, 6, 1);
                    SDL_JoystickSetVirtualButton(first, 1, 1);
                }
            }
            else
            {
                if (console.PlayerTwo != 8 || (frame == expected.Length && console.PlayerOne != 2) ||
                    (frame > expected.Length && console.PlayerOne != 0))
                {
                    throw new InvalidOperationException("Hotplug changed controller assignments or left stale buttons.");
                }
                if (frame == expected.Length)
                {
                    SDL_JoystickDetachVirtual(index);
                }
            }
        }
        cpu.JumpAbsolute(0x8000);
    }

    [DllImport(Library)] private static extern int SDL_Init(uint flags);
    [DllImport(Library)] private static extern int SDL_NumJoysticks();
    [DllImport(Library)] private static extern int SDL_JoystickAttachVirtual(int type, int axes, int buttons, int hats);
    [DllImport(Library)] private static extern int SDL_JoystickDetachVirtual(int index);
    [DllImport(Library)] private static extern nint SDL_JoystickOpen(int index);
    [DllImport(Library)] private static extern int SDL_JoystickSetVirtualButton(nint joystick, int button, byte value);
}
