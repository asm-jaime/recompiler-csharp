namespace NesRecompiler.Runtime;

public readonly record struct SuborKeys
{
    private readonly UInt128 pressed;
    private readonly string? names;

    private SuborKeys(string keys)
    {
        names = keys;
        if (keys == "-")
        {
            return;
        }
        foreach (var key in keys.Split('+'))
        {
            var position = key switch
            {
                "A" => 45, "B" => 71, "C" => 3, "D" => 9, "E" => 5, "F" => 2,
                "G" => 1, "H" => 65, "I" => 25, "J" => 55, "K" => 50, "L" => 26,
                "M" => 51, "N" => 66, "O" => 29, "P" => 61, "Q" => 40, "R" => 69,
                "S" => 10, "T" => 64, "U" => 53, "V" => 7, "W" => 13, "X" => 15,
                "Y" => 49, "Z" => 42,
                "0" => 30, "1" => 46, "2" => 8, "3" => 14, "4" => 0,
                "5" => 6, "6" => 70, "7" => 48, "8" => 54, "9" => 24,
                "F1" => 12, "F2" => 4, "F3" => 68, "F4" => 52,
                "F5" => 28, "F6" => 60, "F7" => 36, "F8" => 20,
                "Left" => 35, "Right" => 19, "Up" => 34, "Down" => 39,
                "Enter" => 33, "Space" => 67, "Backspace" => 17, "Tab" => 43,
                "Esc" => 44, "Shift" => 63, "Ctrl" => 47, "CapsLock" => 41,
                "Home" => 23, "End" => 11, "PageUp" => 21, "PageDown" => 18,
                "Insert" => 16, "Delete" => 22, "Comma" => 27, "Period" => 31,
                "LeftBracket" => 37, "RightBracket" => 32, "Backslash" => 38,
                "Minus" => 56, "Semicolon" => 57, "Quote" => 58, "Slash" => 59, "Equals" => 62,
                _ => throw new FormatException($"Unknown Subor key '{key}'.")
            };
            pressed |= UInt128.One << position;
        }
    }

    public static SuborKeys Parse(string keys) => new(keys);

    public string InputSuffix => names switch
    {
        null => "",
        _ => $",{names}"
    };

    internal byte Read(int row, bool upper)
    {
        if (names is null)
        {
            return 0;
        }
        var shift = row * 8;
        if (upper)
        {
            shift += 4;
        }
        return (byte)(((~pressed >> shift) & 15) << 1);
    }
}
