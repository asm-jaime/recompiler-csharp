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

    private const string Title = "Dendy  |  Enter Start   Shift Select   Arrows Move   X A   Z B   Space Pause   M Sound   Esc Quit";
    private readonly uint[] palette = [
        0x626262, 0x001FB2, 0x2404C8, 0x5200B2, 0x730076, 0x800024, 0x730B00, 0x522800,
        0x244400, 0x005700, 0x005C00, 0x005324, 0x003C76, 0x000000, 0x000000, 0x000000,
        0xABABAB, 0x0D57FF, 0x4B30FF, 0x8A13FF, 0xBC08D6, 0xD21269, 0xC72E00, 0x9D5400,
        0x607B00, 0x209800, 0x00A300, 0x009942, 0x007DB4, 0x000000, 0x000000, 0x000000,
        0xFFFFFF, 0x53AEFF, 0x9085FF, 0xD365FF, 0xFF57FF, 0xFF5DCF, 0xFF7757, 0xFA9E00,
        0xBDC700, 0x7AE700, 0x43F611, 0x26EF7E, 0x2CD5F6, 0x4E4E4E, 0x000000, 0x000000,
        0xFFFFFF, 0xB6E1FF, 0xCED1FF, 0xE9C3FF, 0xFFBCFF, 0xFFBDF4, 0xFFC6C3, 0xFFD59A,
        0xE9E681, 0xCEF481, 0xB6FB9A, 0xA9FAC3, 0xA9F0F4, 0xB8B8B8, 0x000000, 0x000000];
    private readonly uint[] colors = new uint[256 * 240];
    private readonly short[] samples = new short[1024];
    private nint window;
    private nint renderer;
    private nint texture;
    private uint device;

    public void Play(DendyConsole console, IRecompiledProgram program, int limit)
    {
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
                    if (input.ScanCode == 44)
                    {
                        paused = !paused;
                        SDL_SetWindowTitle(window, paused switch { true => "Dendy  |  Paused  |  Space to resume", _ => Title });
                    }
                    if (input.ScanCode == 16)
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
            console.PlayerOne = Buttons(keys, [27, 29, 229, 40, 82, 81, 80, 79]);
            if (Marshal.ReadByte(keys, 225) != 0)
            {
                console.PlayerOne |= 4;
            }
            console.PlayerTwo = Buttons(keys, [14, 13, 24, 12, 26, 22, 4, 7]);
            console.PlayerOne |= ReadController(controllers[0]);
            console.PlayerTwo |= ReadController(controllers[1]);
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

    private byte Buttons(nint keys, ReadOnlySpan<int> codes)
    {
        byte buttons = 0;
        for (var index = 0; index < codes.Length; index++)
        {
            if (Marshal.ReadByte(keys, codes[index]) != 0)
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
