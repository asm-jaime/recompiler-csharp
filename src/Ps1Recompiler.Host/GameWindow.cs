using GenesisRecompiler.Host;
using Ps1Recompiler.Runtime.Hardware;
using Retro.Controls;

namespace Ps1Recompiler.Host;

internal sealed unsafe class GameWindow : IDisposable
{
    private const int WindowWidth = 960;
    private const int WindowHeight = 720;
    private const int SampleRate = 44100;
    private const string FastForwardName = "FastForward";
    private const string QuitName = "Quit";
    private readonly Sdl helper = new();
    private readonly IntPtr window;
    private readonly IntPtr renderer;
    private readonly uint audio;
    private readonly ControlMap controls = new ControlsFile(ControlsFile.DefaultName, Console.Error).Load(new ControlDefaults(
        new Dictionary<string, string>
        {
            ["Up"] = "Up", ["Down"] = "Down", ["Left"] = "Left", ["Right"] = "Right",
            ["Circle"] = "Z", ["Cross"] = "X", ["Square"] = "A", ["Triangle"] = "S",
            ["L1"] = "Q", ["R1"] = "W", ["L2"] = "1", ["R2"] = "2",
            ["Start"] = "Enter", ["Select"] = "Backspace", [FastForwardName] = "Tab", [QuitName] = "Escape"
        },
        new Dictionary<string, string>
        {
            ["Up"] = "DpadUp, LeftStickUp", ["Down"] = "DpadDown, LeftStickDown", ["Left"] = "DpadLeft, LeftStickLeft", ["Right"] = "DpadRight, LeftStickRight",
            ["Circle"] = "B", ["Cross"] = "A", ["Square"] = "X", ["Triangle"] = "Y",
            ["L1"] = "LeftShoulder", ["R1"] = "RightShoulder", ["L2"] = "LeftTrigger", ["R2"] = "RightTrigger",
            ["Start"] = "Start", ["Select"] = "Back", [FastForwardName] = "", [QuitName] = ""
        }));

    private IntPtr texture;
    private int width;
    private int height;

    public GameWindow(string title)
    {
        Sdl.SDL_SetHint("SDL_RENDER_SCALE_QUALITY", "1");
        helper.Check(Sdl.SDL_Init(Sdl.InitVideo | Sdl.InitGameController), "SDL_Init");
        window = helper.CheckPointer(Sdl.SDL_CreateWindow(title, Sdl.WindowPosCentered, Sdl.WindowPosCentered, WindowWidth, WindowHeight,
            Sdl.WindowShown | Sdl.WindowResizable), "SDL_CreateWindow");
        renderer = Sdl.SDL_CreateRenderer(window, -1, 0);
        if (renderer == IntPtr.Zero)
        {
            renderer = helper.CheckPointer(Sdl.SDL_CreateRenderer(window, -1, Sdl.RendererSoftware), "SDL_CreateRenderer");
        }

        for (var index = 0; index < Sdl.SDL_NumJoysticks(); index++)
        {
            Sdl.SDL_GameControllerOpen(index);
        }

        if (Sdl.SDL_InitSubSystem(Sdl.InitAudio) == 0)
        {
            var desired = new Sdl.AudioSpec { Frequency = SampleRate, Format = Sdl.AudioSigned16LittleEndian, Channels = 2, Samples = 1024 };
            audio = Sdl.SDL_OpenAudioDevice(IntPtr.Zero, 0, ref desired, out _, 0);
            if (audio != 0)
            {
                Sdl.SDL_PauseAudioDevice(audio, 0);
            }
        }
    }

    public PadButtons Pressed { get; private set; }

    public bool FastForward { get; private set; }

    public bool Poll()
    {
        while (Sdl.SDL_PollEvent(out var current) != 0)
        {
            switch (current.Type)
            {
                case Sdl.QuitEvent:
                    return false;
                case Sdl.WindowEvent when current.WindowEventId == Sdl.WindowEventClose:
                    return false;
                case Sdl.KeyDownEvent or Sdl.KeyUpEvent:
                    controls.SetKey(current.KeySym, current.Type == Sdl.KeyDownEvent);
                    break;
                case Sdl.ControllerAddedEvent:
                    Sdl.SDL_GameControllerOpen(current.ControllerWhich);
                    break;
                case Sdl.ControllerRemovedEvent:
                    controls.RemoveDevice(current.ControllerWhich);
                    break;
                case Sdl.ControllerButtonDownEvent or Sdl.ControllerButtonUpEvent:
                    controls.SetButton(current.ControllerWhich, current.ControllerButton, current.Type == Sdl.ControllerButtonDownEvent);
                    break;
                case Sdl.ControllerAxisMotionEvent:
                    controls.SetAxis(current.ControllerWhich, current.ControllerButton, current.ControllerAxisValue);
                    break;
            }
        }

        return Apply(controls.Held.ToArray());
    }

    public void Show(VideoFrame frame)
    {
        if (texture == IntPtr.Zero || frame.Width != width || frame.Height != height)
        {
            if (texture != IntPtr.Zero)
            {
                Sdl.SDL_DestroyTexture(texture);
            }

            width = frame.Width;
            height = frame.Height;
            texture = helper.CheckPointer(Sdl.SDL_CreateTexture(renderer, Sdl.PixelFormatRgb24, Sdl.TextureAccessStreaming, width, height), "SDL_CreateTexture");
        }

        fixed (byte* pixels = frame.Rgb)
        {
            helper.Check(Sdl.SDL_UpdateTexture(texture, IntPtr.Zero, (IntPtr)pixels, width * 3), "SDL_UpdateTexture");
        }

        Sdl.SDL_GetRendererOutputSize(renderer, out var outputWidth, out var outputHeight);
        var target = new Sdl.Rect { W = Math.Min(outputWidth, outputHeight * 4 / 3), H = Math.Min(outputHeight, outputWidth * 3 / 4) };
        target.X = (outputWidth - target.W) / 2;
        target.Y = (outputHeight - target.H) / 2;
        Sdl.SDL_SetRenderDrawColor(renderer, 0, 0, 0, 255);
        Sdl.SDL_RenderClear(renderer);
        Sdl.SDL_RenderCopy(renderer, texture, IntPtr.Zero, ref target);
        Sdl.SDL_RenderPresent(renderer);
    }

    public void Play(short[] samples)
    {
        if (audio == 0 || FastForward || Sdl.SDL_GetQueuedAudioSize(audio) > SampleRate)
        {
            return;
        }

        fixed (short* data = samples)
        {
            Sdl.SDL_QueueAudio(audio, (IntPtr)data, (uint)samples.Length * 2);
        }
    }

    public void Dispose()
    {
        if (audio != 0)
        {
            Sdl.SDL_CloseAudioDevice(audio);
        }

        Sdl.SDL_DestroyRenderer(renderer);
        Sdl.SDL_DestroyWindow(window);
        Sdl.SDL_Quit();
    }

    private bool Apply(string[] held)
    {
        FastForward = held.Contains(FastForwardName);
        Pressed = PadButtons.None;
        foreach (var name in held.Where(name => name is not (FastForwardName or QuitName)))
        {
            Pressed |= Enum.Parse<PadButtons>(name);
        }

        return !held.Contains(QuitName);
    }
}
