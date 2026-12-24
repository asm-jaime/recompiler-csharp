using System.Text.Json;

namespace Retro.Controls;

internal sealed class ControlsFile(string path, TextWriter report)
{
    public const string DefaultName = "controls.json";
    private readonly JsonSerializerOptions options = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public ControlMap Load(ControlDefaults defaults)
    {
        var keyboard = new Dictionary<string, string>(defaults.Keyboard, StringComparer.OrdinalIgnoreCase);
        var gamepad = new Dictionary<string, string>(defaults.Gamepad, StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
        {
            Merge(keyboard, gamepad);
        }
        else
        {
            Write(defaults);
        }

        var names = new ControlNames();
        return new ControlMap(Codes("keyboard", keyboard, defaults.Keyboard, names.Key), Codes("gamepad", gamepad, defaults.Gamepad, names.Gamepad));
    }

    private void Merge(Dictionary<string, string> keyboard, Dictionary<string, string> gamepad)
    {
        Dictionary<string, Dictionary<string, string>>? sections;
        try
        {
            sections = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(path), options);
        }
        catch (Exception failure) when (failure is JsonException or IOException or UnauthorizedAccessException)
        {
            report.WriteLine($"{path} cannot be read, so the default controls are used. {failure.Message}");
            return;
        }

        foreach (var (section, entries) in sections ?? [])
        {
            var target = section.ToLowerInvariant() switch
            {
                "keyboard" => keyboard,
                "gamepad" => gamepad,
                _ => null
            };
            if (target is null)
            {
                report.WriteLine($"{path}: unknown section \"{section}\". Use keyboard or gamepad.");
                continue;
            }

            foreach (var (button, inputs) in entries ?? [])
            {
                if (!target.ContainsKey(button))
                {
                    report.WriteLine($"{path}: unknown {section} button \"{button}\". Use {string.Join(", ", target.Keys)}.");
                    continue;
                }

                target[button] = inputs ?? "";
            }
        }
    }

    private void Write(ControlDefaults defaults)
    {
        try
        {
            var sections = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["keyboard"] = defaults.Keyboard, ["gamepad"] = defaults.Gamepad };
            File.WriteAllText(path, JsonSerializer.Serialize(sections, options) + Environment.NewLine);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            report.WriteLine($"{path} cannot be written. {failure.Message}");
        }
    }

    private Dictionary<int, List<string>> Codes(string section, Dictionary<string, string> chosen, IReadOnlyDictionary<string, string> defaults,
        Func<string, int?> find)
    {
        var codes = new Dictionary<int, List<string>>();
        foreach (var button in defaults.Keys)
        {
            foreach (var name in chosen[button].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (find(name) is not { } code)
                {
                    report.WriteLine($"{path}: unknown {section} input \"{name}\" for {button}.");
                    continue;
                }

                if (!codes.TryGetValue(code, out var buttons))
                {
                    buttons = [];
                    codes.Add(code, buttons);
                }

                buttons.Add(button);
            }
        }

        return codes;
    }
}

internal sealed record ControlDefaults(IReadOnlyDictionary<string, string> Keyboard, IReadOnlyDictionary<string, string> Gamepad);

internal sealed class ControlMap(Dictionary<int, List<string>> keyboard, Dictionary<int, List<string>> gamepad)
{
    private const int FirstAxis = 100;
    private const int StickThreshold = 14000;
    private readonly HashSet<int> heldKeys = [];
    private readonly HashSet<(int Device, int Code)> heldInputs = [];

    public IEnumerable<string> Held => HeldKeys.Concat(heldInputs.SelectMany(input => gamepad.GetValueOrDefault(input.Code, [])));

    public IEnumerable<string> HeldKeys => heldKeys.SelectMany(ButtonsOfKey);

    public IEnumerable<string> HeldOn(int device)
    {
        return heldInputs.Where(input => input.Device == device).SelectMany(input => gamepad.GetValueOrDefault(input.Code, []));
    }

    public IReadOnlyList<string> ButtonsOfKey(int key)
    {
        return keyboard.GetValueOrDefault(key, []);
    }

    public void SetKey(int key, bool down)
    {
        if (down)
        {
            heldKeys.Add(key);
        }
        else
        {
            heldKeys.Remove(key);
        }
    }

    public void SetButton(int device, int button, bool down)
    {
        if (down)
        {
            heldInputs.Add((device, button));
        }
        else
        {
            heldInputs.Remove((device, button));
        }
    }

    public void SetAxis(int device, int axis, int position)
    {
        SetButton(device, FirstAxis + axis * 2, position < -StickThreshold);
        SetButton(device, FirstAxis + axis * 2 + 1, position > StickThreshold);
    }

    public void RemoveDevice(int device)
    {
        heldInputs.RemoveWhere(input => input.Device == device);
    }

    public void Clear()
    {
        heldKeys.Clear();
        heldInputs.Clear();
    }
}

internal sealed class ControlNames
{
    private const int ScanCodeKey = 0x40000000;
    private readonly Dictionary<string, int> keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = 13, ["Return"] = 13, ["Escape"] = 27, ["Backspace"] = 8, ["Tab"] = 9, ["Space"] = 32, ["Delete"] = 127,
        ["Comma"] = ',', ["CapsLock"] = ScanCodeKey | 57, ["Insert"] = ScanCodeKey | 73, ["Home"] = ScanCodeKey | 74,
        ["PageUp"] = ScanCodeKey | 75, ["End"] = ScanCodeKey | 77, ["PageDown"] = ScanCodeKey | 78,
        ["Right"] = ScanCodeKey | 79, ["Left"] = ScanCodeKey | 80, ["Down"] = ScanCodeKey | 81, ["Up"] = ScanCodeKey | 82,
        ["KeypadDivide"] = ScanCodeKey | 84, ["KeypadMultiply"] = ScanCodeKey | 85, ["KeypadMinus"] = ScanCodeKey | 86,
        ["KeypadPlus"] = ScanCodeKey | 87, ["KeypadEnter"] = ScanCodeKey | 88, ["Keypad0"] = ScanCodeKey | 98, ["KeypadPeriod"] = ScanCodeKey | 99,
        ["LeftCtrl"] = ScanCodeKey | 224, ["LeftShift"] = ScanCodeKey | 225, ["LeftAlt"] = ScanCodeKey | 226,
        ["RightCtrl"] = ScanCodeKey | 228, ["RightShift"] = ScanCodeKey | 229, ["RightAlt"] = ScanCodeKey | 230
    };

    private readonly string[] gamepad =
    [
        "A", "B", "X", "Y", "Back", "Guide", "Start", "LeftStick", "RightStick", "LeftShoulder", "RightShoulder", "DpadUp", "DpadDown", "DpadLeft", "DpadRight"
    ];

    private readonly string[] axes =
    [
        "LeftStickLeft", "LeftStickRight", "LeftStickUp", "LeftStickDown", "RightStickLeft", "RightStickRight", "RightStickUp", "RightStickDown",
        "", "LeftTrigger", "", "RightTrigger"
    ];

    public ControlNames()
    {
        for (var number = 1; number <= 12; number++)
        {
            keys.Add($"F{number}", ScanCodeKey | 57 + number);
        }

        for (var number = 1; number <= 9; number++)
        {
            keys.Add($"Keypad{number}", ScanCodeKey | 88 + number);
        }
    }

    public int? Key(string name)
    {
        if (keys.TryGetValue(name, out var code))
        {
            return code;
        }

        if (name.Length == 1 && name[0] is > ' ' and < (char)127)
        {
            return char.ToLowerInvariant(name[0]);
        }

        return null;
    }

    public int? Gamepad(string name)
    {
        var button = Find(gamepad, name);
        if (button >= 0)
        {
            return button;
        }

        var axis = Find(axes, name);
        if (axis >= 0)
        {
            return 100 + axis;
        }

        return null;
    }

    private int Find(string[] names, string name)
    {
        return Array.FindIndex(names, candidate => candidate.Length > 0 && candidate.Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
