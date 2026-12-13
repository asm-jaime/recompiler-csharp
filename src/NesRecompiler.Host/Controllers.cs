using System.Runtime.InteropServices;

namespace NesRecompiler.Host;

internal sealed partial class GameWindow
{
    private const int StickThreshold = 12000;
    private readonly nint[] controllers = new nint[2];

    private void RefreshControllers()
    {
        for (var slot = 0; slot < controllers.Length; slot++)
        {
            if (controllers[slot] != 0 && SDL_GameControllerGetAttached(controllers[slot]) == 0)
            {
                SDL_GameControllerClose(controllers[slot]);
                controllers[slot] = 0;
            }
        }
        for (var index = 0; index < SDL_NumJoysticks(); index++)
        {
            var slot = Array.IndexOf(controllers, 0);
            if (slot < 0)
            {
                return;
            }
            if (SDL_IsGameController(index) == 0)
            {
                continue;
            }
            var controller = SDL_GameControllerOpen(index);
            if (controller == 0)
            {
                Console.Error.WriteLine($"Cannot open gamepad {index}. {Error()}");
                continue;
            }
            if (controllers.Contains(controller))
            {
                SDL_GameControllerClose(controller);
                continue;
            }
            controllers[slot] = controller;
        }
    }

    private byte ReadController(nint controller)
    {
        if (controller == 0)
        {
            return 0;
        }
        ReadOnlySpan<byte> masks = [1, 2, 2, 1, 4, 0, 8, 0, 0, 0, 0, 16, 32, 64, 128];
        byte buttons = 0;
        for (var button = 0; button < masks.Length; button++)
        {
            if (masks[button] != 0 && SDL_GameControllerGetButton(controller, button) != 0)
            {
                buttons |= masks[button];
            }
        }
        if ((buttons & 0xC0) == 0)
        {
            buttons |= StickDirection(SDL_GameControllerGetAxis(controller, 0), 64, 128);
        }
        if ((buttons & 0x30) == 0)
        {
            buttons |= StickDirection(SDL_GameControllerGetAxis(controller, 1), 16, 32);
        }
        return buttons;
    }

    private byte StickDirection(short position, byte negative, byte positive) => position switch
    {
        <= -StickThreshold => negative,
        >= StickThreshold => positive,
        _ => 0
    };

    [DllImport(Library)] private static extern int SDL_SetHint(string name, string value);
    [DllImport(Library)] private static extern int SDL_NumJoysticks();
    [DllImport(Library)] private static extern int SDL_IsGameController(int index);
    [DllImport(Library)] private static extern nint SDL_GameControllerOpen(int index);
    [DllImport(Library)] private static extern int SDL_GameControllerGetAttached(nint controller);
    [DllImport(Library)] private static extern short SDL_GameControllerGetAxis(nint controller, int axis);
    [DllImport(Library)] private static extern byte SDL_GameControllerGetButton(nint controller, int button);
    [DllImport(Library)] private static extern void SDL_GameControllerClose(nint controller);
}
