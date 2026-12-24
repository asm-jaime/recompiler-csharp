using System.Runtime.InteropServices;

namespace NesRecompiler.Host;

internal sealed partial class GameWindow
{
    private const int ControllerButtons = 15;
    private const int ControllerAxes = 6;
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

    private void ReadController(int slot)
    {
        if (controllers[slot] == 0)
        {
            controls.RemoveDevice(slot);
            return;
        }
        for (var button = 0; button < ControllerButtons; button++)
        {
            controls.SetButton(slot, button, SDL_GameControllerGetButton(controllers[slot], button) != 0);
        }
        for (var axis = 0; axis < ControllerAxes; axis++)
        {
            controls.SetAxis(slot, axis, SDL_GameControllerGetAxis(controllers[slot], axis));
        }
    }

    [DllImport(Library)] private static extern int SDL_SetHint(string name, string value);
    [DllImport(Library)] private static extern int SDL_NumJoysticks();
    [DllImport(Library)] private static extern int SDL_IsGameController(int index);
    [DllImport(Library)] private static extern nint SDL_GameControllerOpen(int index);
    [DllImport(Library)] private static extern int SDL_GameControllerGetAttached(nint controller);
    [DllImport(Library)] private static extern short SDL_GameControllerGetAxis(nint controller, int axis);
    [DllImport(Library)] private static extern byte SDL_GameControllerGetButton(nint controller, int button);
    [DllImport(Library)] private static extern void SDL_GameControllerClose(nint controller);
}
