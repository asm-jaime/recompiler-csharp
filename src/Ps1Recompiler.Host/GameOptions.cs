namespace Ps1Recompiler.Host;

public sealed class GameOptions
{
    public const string Usage = """
        GAME DISC [--play] [--bios FILE_OR_FOLDER] [--files FOLDER] [--card FILE]
             [--frames N] [--shots FOLDER [--every N]] [--input FILE] [--wave FILE] [--console] [--no-mods] [--mod NAME]
          --play     open a window. controls.json in the current folder holds the keys and gamepad buttons.
                     The first start writes it. Edit it and start the game again
          --bios     use a console BIOS dump instead of the bundled OpenBIOS
          --files    replace disc files with same-size files from this folder, keeping the disc image unchanged
          --no-mods  ignore the mods folder beside the game
          --mod      use another version of a mod, for example mods/english-raw instead of mods/english
          --input    lines of FRAME[-LAST] BUTTON ... for runs without a window
        """;

    public string Disc { get; private set; } = "";

    public string? Bios { get; private set; }

    public string? Files { get; private set; }

    public string? Card { get; private set; }

    public string? Shots { get; private set; }

    public string? Input { get; private set; }

    public string? Wave { get; private set; }

    public string? Mod { get; private set; }

    public bool Play { get; private set; }

    public bool NoMods { get; private set; }

    public bool Console { get; private set; }

    public int Frames { get; private set; } = 600;

    public int Every { get; private set; } = 60;

    public static GameOptions Parse(string[] arguments)
    {
        var options = new GameOptions();
        for (var index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index])
            {
                case "--play":
                    options.Play = true;
                    break;
                case "--no-mods":
                    options.NoMods = true;
                    break;
                case "--console":
                    options.Console = true;
                    break;
                case var name when name.StartsWith("--"):
                    index++;
                    if (index == arguments.Length)
                    {
                        throw new ArgumentException($"{name} needs a value.");
                    }

                    options.Set(name, arguments[index]);
                    break;
                default:
                    options.Disc = arguments[index];
                    break;
            }
        }

        if (options.Disc.Length == 0)
        {
            throw new ArgumentException(Usage);
        }

        return options;
    }

    private void Set(string name, string value)
    {
        switch (name)
        {
            case "--bios":
                Bios = value;
                break;
            case "--files":
                Files = value;
                break;
            case "--card":
                Card = value;
                break;
            case "--frames":
                Frames = int.Parse(value);
                break;
            case "--shots":
                Shots = value;
                break;
            case "--every":
                Every = int.Parse(value);
                break;
            case "--mod":
                Mod = value;
                break;
            case "--input":
                Input = value;
                break;
            case "--wave":
                Wave = value;
                break;
            default:
                throw new ArgumentException($"Unknown option {name}.\n{Usage}");
        }
    }
}
