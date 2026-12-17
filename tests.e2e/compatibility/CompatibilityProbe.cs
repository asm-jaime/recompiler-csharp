using NesRecompiler.Runtime;

namespace NesRecompiler;

internal sealed class CompatibilityResult
{
    public string Load { get; set; } = "skipped";
    public string Compile { get; set; } = "skipped";
    public string Boot { get; set; } = "skipped";
    public string Gameplay { get; set; } = "skipped";
    public int Frames { get; set; }
    public int DifferentFrames { get; set; }
    public int FirstPicture { get; set; }
    public BusAccess? FirstUnmappedWrite { get; set; }
    public string Error { get; set; } = "";
}

internal sealed class CompatibilityProbe(int bootFrames, int playFrames, CartridgeDatabase? database = null)
{
    public CompatibilityResult Check(byte[] image, Func<NromCartridge, IRecompiledProgram> compile)
    {
        var result = new CompatibilityResult();
        try
        {
            result.Load = "failed";
            var cartridge = NromCartridge.FromImage(image, database?.Find(image));
            result.Load = "passed";
            result.Compile = "failed";
            var program = compile(cartridge);
            result.Compile = "passed";
            result.Boot = "failed";
            var player = DendyConsole.PowerOn(cartridge);
            var control = DendyConsole.PowerOn(cartridge);
            player.UnmappedWrite = control.UnmappedWrite = access => result.FirstUnmappedWrite ??= access;
            for (var frame = 0; frame < bootFrames; frame++)
            {
                player.RunFrame(program);
                Observe(player);
                control.RunFrame(program);
            }
            result.Boot = result.FirstPicture switch
            {
                0 => "blank",
                _ => "picture"
            };
            result.Gameplay = "failed";
            for (var frame = 0; frame < playFrames; frame++)
            {
                var phase = frame % 120;
                control.PlayerOne = phase switch
                {
                    < 6 => 8,
                    _ => 0
                };
                player.PlayerOne = phase switch
                {
                    < 12 => control.PlayerOne,
                    < 42 => 128,
                    < 58 => 129,
                    < 76 => 2,
                    < 90 => 32,
                    < 112 => 64,
                    _ => 0
                };
                player.RunFrame(program);
                Observe(player);
                control.RunFrame(program);
                if (!player.Pixels.AsSpan().SequenceEqual(control.Pixels))
                {
                    result.DifferentFrames++;
                }
            }
            result.Gameplay = (result.DifferentFrames, result.FirstPicture) switch
            {
                (>= 3, > 0) => "input-response",
                _ => "unconfirmed"
            };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            result.Error = error.Message;
        }
        return result;

        void Observe(DendyConsole console)
        {
            result.Frames = console.Frame;
            if (result.FirstPicture == 0 && console.Pixels.AsSpan().ContainsAnyExcept(console.Pixels[0]))
            {
                result.FirstPicture = console.Frame;
            }
        }
    }
}

internal sealed class CompatibilitySummary
{
    private readonly Dictionary<int, List<CompatibilityResult>> groups = [];

    public void Add(int? mapper, CompatibilityResult result)
    {
        var key = mapper ?? -1;
        if (!groups.TryGetValue(key, out var results))
        {
            results = [];
            groups.Add(key, results);
        }
        results.Add(result);
    }

    public string Table()
    {
        var rows = new List<string>
        {
            "| Mapper | Files | Loaded | Compiled | Boot completed | Picture during boot | Replay completed | Input response |",
            "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |"
        };
        foreach (var (key, results) in groups.OrderBy(group => group.Key))
        {
            var name = key switch
            {
                -1 => "No iNES header",
                _ => key.ToString()
            };
            rows.Add(Row(name, results));
        }
        rows.Add(Row("Total", groups.Values.SelectMany(group => group).ToList()));
        return string.Join(Environment.NewLine, rows);
    }

    private string Row(string name, List<CompatibilityResult> results)
    {
        var loaded = results.Count(item => item.Load == "passed");
        var compiled = results.Count(item => item.Compile == "passed");
        var booted = results.Count(item => item.Boot is "blank" or "picture");
        var picture = results.Count(item => item.Boot == "picture");
        var completed = results.Count(item => item.Gameplay is "input-response" or "unconfirmed");
        var response = results.Count(item => item.Gameplay == "input-response");
        return $"| {name} | {results.Count} | {loaded} | {compiled} | {booted} | {picture} | {completed} | {response} |";
    }
}
