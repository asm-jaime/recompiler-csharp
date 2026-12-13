using System.Runtime.InteropServices;
using NesRecompiler.Host;
using NesRecompiler.Runtime;

internal sealed class LeftStickProbe : IRecompiledProgram
{
    private const string Library = "libSDL2-2.0.so.0";
    private readonly (short X, short Y, byte First, byte Second)[] moves =
    [
        (0, 0, 1, 2),
        (7000, -7000, 1, 2),
        (-25000, 0, 65, 130),
        (25000, 0, 129, 66),
        (0, -25000, 17, 34),
        (0, 25000, 33, 18),
        (-25000, -25000, 81, 162),
        (0, 0, 1, 2)
    ];
    private DendyConsole console = null!;
    private nint first;
    private nint second;
    private int frame = -1;

    public void Run()
    {
        if (SDL_Init(0x2020) < 0)
        {
            throw new InvalidOperationException("SDL initialization failed.");
        }
        var image = new byte[16 + 16384];
        "NES\x1A"u8.CopyTo(image);
        image[4] = 1;
        image[16 + 0x3FFD] = 0x80;
        image[16] = 0x4C;
        image[18] = 0x80;
        console = DendyConsole.PowerOn(NromCartridge.FromINes(image));
        using var window = new GameWindow();
        first = SDL_JoystickOpen(SDL_JoystickAttachVirtual(1, 6, 15, 0));
        second = SDL_JoystickOpen(SDL_JoystickAttachVirtual(1, 6, 15, 0));
        SDL_JoystickSetVirtualButton(first, 0, 1);
        SDL_JoystickSetVirtualButton(second, 1, 1);
        SDL_JoystickSetVirtualAxis(first, 2, 30000);
        window.Play(console, this, moves.Length);
        if (frame != moves.Length - 1)
        {
            throw new InvalidOperationException("Left stick probe stopped early.");
        }
        Console.WriteLine("Both left sticks passed directions, diagonals, dead zone, face buttons and release.");
    }

    public void Step(RecompiledMachine cpu)
    {
        if (frame != console.Frame)
        {
            frame = console.Frame;
            var move = moves[frame];
            if (console.PlayerOne != move.First || console.PlayerTwo != move.Second)
            {
                throw new InvalidOperationException($"Stick frame {frame} expected {move.First}, {move.Second}, got {console.PlayerOne}, {console.PlayerTwo}.");
            }
            if (frame + 1 < moves.Length)
            {
                var next = moves[frame + 1];
                SDL_JoystickSetVirtualAxis(first, 0, next.X);
                SDL_JoystickSetVirtualAxis(first, 1, next.Y);
                SDL_JoystickSetVirtualAxis(second, 0, (short)-next.X);
                SDL_JoystickSetVirtualAxis(second, 1, (short)-next.Y);
            }
        }
        cpu.JumpAbsolute(0x8000);
    }

    [DllImport(Library)] private static extern int SDL_Init(uint flags);
    [DllImport(Library)] private static extern int SDL_JoystickAttachVirtual(int type, int axes, int buttons, int hats);
    [DllImport(Library)] private static extern nint SDL_JoystickOpen(int index);
    [DllImport(Library)] private static extern int SDL_JoystickSetVirtualButton(nint joystick, int button, byte value);
    [DllImport(Library)] private static extern int SDL_JoystickSetVirtualAxis(nint joystick, int axis, short value);
}
