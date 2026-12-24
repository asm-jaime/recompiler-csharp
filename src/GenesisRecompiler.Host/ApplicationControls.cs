using GenesisRecompiler.Runtime.Hardware;
using Retro.Controls;

namespace GenesisRecompiler.Host;

internal readonly record struct ApplicationPadState(GenesisButtons Held, GenesisButtons Pressed, GenesisButtons Released);

internal sealed class ApplicationControls(ControlMap map)
{
    private readonly HashSet<int> keys = [];
    private readonly HashSet<int> keyPresses = [];
    private GenesisButtons previous;

    public static ControlDefaults Defaults { get; } = new(
        new Dictionary<string, string>
        {
            ["Up"] = "Up", ["Down"] = "Down", ["Left"] = "Left", ["Right"] = "Right",
            ["A"] = "Z", ["B"] = "X", ["C"] = "C", ["Start"] = "Enter"
        },
        new Dictionary<string, string>
        {
            ["Up"] = "DpadUp, LeftStickUp", ["Down"] = "DpadDown, LeftStickDown", ["Left"] = "DpadLeft, LeftStickLeft", ["Right"] = "DpadRight, LeftStickRight",
            ["A"] = "Y", ["B"] = "B", ["C"] = "A", ["Start"] = "Start"
        });

    public void SetKey(int key, bool pressed)
    {
        map.SetKey(key, pressed);
        if (!pressed)
        {
            keys.Remove(key);
        }
        else if (keys.Add(key))
        {
            keyPresses.Add(key);
        }
    }

    public bool TakeKeyPress(int key)
    {
        return keyPresses.Remove(key);
    }

    public void SetControllerButton(int instance, byte button, bool pressed)
    {
        map.SetButton(instance, button, pressed);
    }

    public void SetControllerAxis(int instance, byte axis, short value)
    {
        map.SetAxis(instance, axis, value);
    }

    public void RemoveController(int instance)
    {
        map.RemoveDevice(instance);
    }

    public void LoseFocus()
    {
        map.Clear();
        keys.Clear();
        keyPresses.Clear();
    }

    public ApplicationPadState AdvanceTick()
    {
        var held = GenesisButtons.None;
        foreach (var name in map.Held)
        {
            held |= Enum.Parse<GenesisButtons>(name);
        }

        var state = new ApplicationPadState(held, held & ~previous, previous & ~held);
        previous = held;
        return state;
    }
}
