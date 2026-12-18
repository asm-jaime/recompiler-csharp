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

    private const string Title = "Enter Start   M Select   Arrows Move   Z A   X B   Space Pause   F10 Sound   F11 Reset   Esc Quit";
    private const int MuteScanCode = 67;
    private const int ResetScanCode = 68;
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
        var subor = console.Keys != default;
        var controls = subor switch
        {
            true => "Subor keyboard   Pause to pause   F10 Sound   F11 Reset   F12 Quit",
            false => Title
        };
        var title = $"{console.RegionName}  |  {controls}";
        var quitKey = subor switch { true => 69, false => 41 };
        var pauseKey = subor switch { true => 72, false => 44 };
        var resume = subor switch { true => "Pause", false => "Space" };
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
        window = Check(SDL_CreateWindow(title, centered, centered, 768, 720, 0x24));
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
                if (input.Type == 0x100 || (input.Type == 0x300 && input.ScanCode == quitKey))
                {
                    return;
                }
                if (input.Type == 0x300 && input.Repeat == 0)
                {
                    pressedThisFrame.Add(input.ScanCode);
                    if (input.ScanCode == pauseKey)
                    {
                        paused = !paused;
                        SDL_SetWindowTitle(window, paused switch { true => $"{console.RegionName}  |  Paused  |  {resume} to resume", _ => title });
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
            if (subor)
            {
                console.PlayerOne = 0;
                console.PlayerTwo = 0;
                console.Keys = ReadKeyboard(keys);
            }
            else
            {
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
            }
            console.PlayerOne |= ReadController(controllers[0]);
            console.PlayerTwo |= ReadController(controllers[1]);
            console.ResetPressed = pressedThisFrame.Contains(ResetScanCode);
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

            deadline += console.FrameSeconds;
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

    private readonly (int ScanCode, string Name)[] keyboardKeys =
    [
        (4, "A"), (5, "B"), (6, "C"), (7, "D"), (8, "E"), (9, "F"), (10, "G"),
        (11, "H"), (12, "I"), (13, "J"), (14, "K"), (15, "L"), (16, "M"), (17, "N"),
        (18, "O"), (19, "P"), (20, "Q"), (21, "R"), (22, "S"), (23, "T"), (24, "U"),
        (25, "V"), (26, "W"), (27, "X"), (28, "Y"), (29, "Z"),
        (30, "1"), (31, "2"), (32, "3"), (33, "4"), (34, "5"),
        (35, "6"), (36, "7"), (37, "8"), (38, "9"), (39, "0"),
        (40, "Enter"), (41, "Esc"), (42, "Backspace"), (43, "Tab"), (44, "Space"),
        (45, "Minus"), (46, "Equals"), (47, "LeftBracket"), (48, "RightBracket"),
        (49, "Backslash"), (51, "Semicolon"), (52, "Quote"), (54, "Comma"),
        (55, "Period"), (56, "Slash"), (57, "CapsLock"),
        (58, "F1"), (59, "F2"), (60, "F3"), (61, "F4"),
        (62, "F5"), (63, "F6"), (64, "F7"), (65, "F8"),
        (73, "Insert"), (74, "Home"), (75, "PageUp"), (76, "Delete"),
        (77, "End"), (78, "PageDown"), (79, "Right"), (80, "Left"),
        (81, "Down"), (82, "Up"), (KeypadEnterScanCode, "Enter"),
        (224, "Ctrl"), (225, "Shift"), (228, "Ctrl"), (229, "Shift")
    ];

    private SuborKeys ReadKeyboard(nint keys)
    {
        var held = new List<string>();
        foreach (var key in keyboardKeys)
        {
            if (KeyDown(keys, key.ScanCode) && !held.Contains(key.Name))
            {
                held.Add(key.Name);
            }
        }
        if (held.Count == 0)
        {
            return SuborKeys.Parse("-");
        }
        return SuborKeys.Parse(string.Join('+', held));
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
