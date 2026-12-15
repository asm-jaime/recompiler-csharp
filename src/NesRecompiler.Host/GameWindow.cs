using System.Diagnostics;
using System.Runtime.InteropServices;
using NesRecompiler.Runtime;

namespace NesRecompiler.Host;

internal sealed partial class GameWindow : IDisposable
{
    private const string Library = "SDL2";

    static GameWindow()
    {
        if (OperatingSystem.IsLinux())
        {
            NativeLibrary.SetDllImportResolver(typeof(GameWindow).Assembly, (name, assembly, path) =>
            {
                if (name == Library)
                {
                    return NativeLibrary.Load("libSDL2-2.0.so.0", assembly, path);
                }
                return 0;
            });
        }
    }

    private const string Title = "Dendy  |  Enter Start   M Select   Arrows Move   Z A   X B   Space Pause   F10 Sound   Esc Quit";
    private const int MuteScanCode = 67;
    private const int KeypadEnterScanCode = 88;
    private readonly HashSet<int> pressedThisFrame = [];
    private readonly uint[] palette = new DisplayPalette().Colors;
    private readonly uint[] colors = new uint[256 * 240];
    private readonly short[] samples = new short[1024];
    private nint window;
    private nint renderer;
    private nint texture;
    private uint device;

    public void Play(DendyConsole console, IRecompiledProgram program, int limit, TextWriter? output)
    {
        var log = output switch { null => null, _ => new InputLog(output) };
        Check(SDL_Init(0x20));
        SDL_SetHint("SDL_GAMECONTROLLER_USE_BUTTON_LABELS", "1");
        if (SDL_InitSubSystem(0x2000) == 0)
        {
            RefreshControllers();
        }
        else
        {
            Console.Error.WriteLine($"Gamepads disabled. {Error()}");
        }
        const int centered = 0x2FFF0000;
        window = Check(SDL_CreateWindow(Title, centered, centered, 768, 720, 0x24));
        renderer = Check(SDL_CreateRenderer(window, -1, 0));
        Check(SDL_RenderSetLogicalSize(renderer, 256, 240));
        texture = Check(SDL_CreateTexture(renderer, 0x16362004, 1, 256, 240));
        if (SDL_InitSubSystem(0x10) == 0)
        {
            var format = new AudioSpec { Frequency = 48000, Format = 0x8010, Channels = 1, Samples = 1024 };
            device = SDL_OpenAudioDevice(0, 0, ref format, 0, 0);
        }
        if (device != 0)
        {
            SDL_PauseAudioDevice(device, 0);
        }
        else
        {
            Console.Error.WriteLine($"Audio disabled. {Error()}");
        }

        var timer = Stopwatch.StartNew();
        var deadline = timer.Elapsed.TotalSeconds;
        var paused = false;
        var muted = false;
        while (console.Frame < limit)
        {
            pressedThisFrame.Clear();
            while (SDL_PollEvent(out var input) != 0)
            {
                if (input.Type is 0x653 or 0x654)
                {
                    RefreshControllers();
                }
                if (input.Type == 0x100 || (input.Type == 0x300 && input.ScanCode == 41))
                {
                    return;
                }
                if (input.Type == 0x300 && input.Repeat == 0)
                {
                    pressedThisFrame.Add(input.ScanCode);
                    if (input.ScanCode == 44)
                    {
                        paused = !paused;
                        SDL_SetWindowTitle(window, paused switch { true => "Dendy  |  Paused  |  Space to resume", _ => Title });
                    }
                    if (input.ScanCode == MuteScanCode)
                    {
                        muted = !muted;
                    }
                    if ((paused || muted) && device != 0)
                    {
                        SDL_ClearQueuedAudio(device);
                    }
                }
            }
            if (paused)
            {
                Thread.Sleep(10);
                deadline = timer.Elapsed.TotalSeconds;
                continue;
            }

            var keys = SDL_GetKeyboardState(0);
            console.PlayerOne = Buttons(keys, [29, 27, 16, 40, 82, 81, 80, 79]);
            if (KeyDown(keys, 225) || KeyDown(keys, 229))
            {
                console.PlayerOne |= 4;
            }
            if (KeyDown(keys, KeypadEnterScanCode))
            {
                console.PlayerOne |= 8;
            }
            console.PlayerTwo = Buttons(keys, [14, 13, 24, 12, 26, 22, 4, 7]);
            console.PlayerOne |= ReadController(controllers[0]);
            console.PlayerTwo |= ReadController(controllers[1]);
            log?.Capture(console);
            console.RunFrame(program);
            if (!muted && device != 0)
            {
                if (SDL_GetQueuedAudioSize(device) > 12000)
                {
                    SDL_ClearQueuedAudio(device);
                }
                console.Samples.CopyTo(samples);
                Check(SDL_QueueAudio(device, samples, (uint)(console.Samples.Length * 2)));
            }
            for (var index = 0; index < colors.Length; index++)
            {
                colors[index] = 0xFF000000 | palette[console.Pixels[index]];
            }
            Check(SDL_UpdateTexture(texture, 0, colors, 256 * 4));
            Check(SDL_RenderClear(renderer));
            Check(SDL_RenderCopy(renderer, texture, 0, 0));
            SDL_RenderPresent(renderer);

            deadline += DendyConsole.CyclesPerFrame / 1773448.0;
            var remaining = deadline - timer.Elapsed.TotalSeconds;
            if (remaining > 0)
            {
                Thread.Sleep(TimeSpan.FromSeconds(remaining));
            }
            else if (remaining < -0.1)
            {
                deadline = timer.Elapsed.TotalSeconds;
            }
        }
    }

    private bool KeyDown(nint keys, int scanCode)
    {
        return pressedThisFrame.Contains(scanCode) || Marshal.ReadByte(keys, scanCode) != 0;
    }

    private byte Buttons(nint keys, ReadOnlySpan<int> codes)
    {
        byte buttons = 0;
        for (var index = 0; index < codes.Length; index++)
        {
            if (KeyDown(keys, codes[index]))
            {
                buttons |= (byte)(1 << index);
            }
        }
        return buttons;
    }

    private string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "SDL error";

    private nint Check(nint handle)
    {
        if (handle == 0)
        {
            throw new InvalidOperationException(Error());
        }
        return handle;
    }

    private void Check(int code)
    {
        if (code < 0)
        {
            throw new InvalidOperationException(Error());
        }
    }

    public void Dispose()
    {
        if (device != 0)
        {
            SDL_CloseAudioDevice(device);
        }
        foreach (var controller in controllers)
        {
            if (controller != 0)
            {
                SDL_GameControllerClose(controller);
            }
        }
        SDL_DestroyTexture(texture);
        SDL_DestroyRenderer(renderer);
        SDL_DestroyWindow(window);
        SDL_Quit();
    }

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct InputEvent
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(13)] public byte Repeat;
        [FieldOffset(16)] public int ScanCode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioSpec
    {
        public int Frequency;
        public ushort Format;
        public byte Channels;
        public byte Silence;
        public ushort Samples;
        public ushort Padding;
        public uint Size;
        public nint Callback;
        public nint UserData;
    }

    [DllImport(Library)] private static extern int SDL_Init(uint flags);
    [DllImport(Library)] private static extern int SDL_InitSubSystem(uint flags);
    [DllImport(Library)] private static extern void SDL_Quit();
    [DllImport(Library)] private static extern nint SDL_GetError();
    [DllImport(Library)] private static extern nint SDL_CreateWindow(string title, int x, int y, int w, int h, uint flags);
    [DllImport(Library)] private static extern void SDL_SetWindowTitle(nint handle, string title);
    [DllImport(Library)] private static extern void SDL_DestroyWindow(nint handle);
    [DllImport(Library)] private static extern nint SDL_CreateRenderer(nint window, int index, uint flags);
    [DllImport(Library)] private static extern void SDL_DestroyRenderer(nint renderer);
    [DllImport(Library)] private static extern int SDL_RenderSetLogicalSize(nint renderer, int w, int h);
    [DllImport(Library)] private static extern nint SDL_CreateTexture(nint renderer, uint format, int access, int w, int h);
    [DllImport(Library)] private static extern void SDL_DestroyTexture(nint texture);
    [DllImport(Library)] private static extern int SDL_UpdateTexture(nint texture, nint rect, uint[] pixels, int pitch);
    [DllImport(Library)] private static extern int SDL_RenderClear(nint renderer);
    [DllImport(Library)] private static extern int SDL_RenderCopy(nint renderer, nint texture, nint src, nint dst);
    [DllImport(Library)] private static extern void SDL_RenderPresent(nint renderer);
    [DllImport(Library)] private static extern int SDL_PollEvent(out InputEvent input);
    [DllImport(Library)] private static extern nint SDL_GetKeyboardState(nint count);
    [DllImport(Library)] private static extern uint SDL_OpenAudioDevice(nint name, int capture, ref AudioSpec desired, nint obtained, int changes);
    [DllImport(Library)] private static extern void SDL_CloseAudioDevice(uint id);
    [DllImport(Library)] private static extern void SDL_PauseAudioDevice(uint id, int paused);
    [DllImport(Library)] private static extern int SDL_QueueAudio(uint id, short[] data, uint bytes);
    [DllImport(Library)] private static extern uint SDL_GetQueuedAudioSize(uint id);
    [DllImport(Library)] private static extern void SDL_ClearQueuedAudio(uint id);
}
