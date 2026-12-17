using System.Diagnostics;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using NesRecompiler;
using NesRecompiler.Cli;

CartridgeDatabase? database = null;
if (args is [.., "--database", var databaseFile])
{
    using var xml = File.OpenRead(databaseFile);
    database = new CartridgeDatabase(xml);
    args = args[..^2];
}
var pages = args is [.., "--pages"];
var full = args is [.., "--full"];
if (pages || full)
{
    args = args[..^1];
}
if (args.Length is < 2 or > 5)
{
    Console.Error.WriteLine("Usage: Compatibility COLLECTION OUTPUT.jsonl [workers [boot-frames [play-frames]]] [--pages|--full] [--database NES20DB.xml]");
    return 2;
}

var root = Path.GetFullPath(args[0]);
var workers = Positive(2, 1);
var boot = Positive(3, 120);
var play = Positive(4, 360);
var probe = new CompatibilityProbe(boot, play, database);
var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".nes", ".fds", ".unf", ".unif", ".fcn", ".bin" };
var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
    .Where(path => extensions.Contains(Path.GetExtension(path))).Order(StringComparer.Ordinal).ToList();
using var output = new StreamWriter(new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read));
output.AutoFlush = true;
var count = 0;
var summary = new CompatibilitySummary();
var defaults = new CompatibilitySummary();
var backend = (pages, full) switch
{
    (_, true) => "C# full program",
    (true, _) => "C# pages",
    _ => "C# trace methods"
};
Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = workers }, path =>
{
    var watch = Stopwatch.StartNew();
    var image = File.ReadAllBytes(path);
    var hash = Convert.ToHexString(SHA256.HashData(image));
    int? mapper = null;
    int? submapper = null;
    if (image.Length >= 16 && image.AsSpan().StartsWith("NES\x1A"u8))
    {
        mapper = (image[6] >> 4) | (image[7] & 240);
        if ((image[7] & 12) == 8)
        {
            mapper |= (image[8] & 15) << 8;
            submapper = image[8] >> 4;
        }
    }
    var context = new AssemblyLoadContext(null, isCollectible: true);
    long compileMs = 0;
    try
    {
        var result = probe.Check(image, cartridge =>
        {
            if (database is not null)
            {
                mapper = cartridge.MapperNumber;
                submapper = cartridge.Submapper;
            }
            var started = watch.ElapsedMilliseconds;
            var compiler = new TraceCompiler();
            var pipeline = new NesPipeline();
            if (full)
            {
                var program = compiler.Compile(pipeline.CompileFullGame(cartridge), context);
                compileMs = watch.ElapsedMilliseconds - started;
                return program;
            }
            var game = pipeline.CompileGame(cartridge, forTrace: true);
            var compiled = pages switch
            {
                true => compiler.Compile(game.Source, context),
                false => compiler.Compile(cartridge, game.Instructions, context)
            };
            compileMs = watch.ElapsedMilliseconds - started;
            return compiled;
        });
        var entry = JsonSerializer.Serialize(new
        {
            File = Path.GetRelativePath(root, path),
            Sha256 = hash,
            Mapper = mapper,
            Submapper = submapper,
            Compiler = backend,
            Timing = "Dendy",
            BootFrames = boot,
            PlayFrames = play,
            CompileMs = compileMs,
            TotalMs = watch.ElapsedMilliseconds,
            Result = result
        });
        lock (output)
        {
            output.WriteLine(entry);
            summary.Add(mapper, result);
            if (Path.GetDirectoryName(path) == Path.TrimEndingDirectorySeparator(root) &&
                Path.GetExtension(path).Equals(".nes", StringComparison.OrdinalIgnoreCase))
            {
                defaults.Add(mapper, result);
            }
            count++;
            if (count % 25 == 0 || count == files.Count)
            {
                Console.Error.WriteLine($"{count}/{files.Count}");
            }
        }
    }
    finally
    {
        context.Unload();
    }
});
Console.WriteLine($"# NES compatibility on Dendy timing with {backend}");
Console.WriteLine();
Console.WriteLine($"Both runs start from reset. Boot lasts {boot} frames. Replay adds {play} frames with matching Start presses.");
Console.WriteLine("A picture has at least two palette indices. Input response requires at least three different frames between the two runs after adding direction and action buttons. Menus can respond too.");
Console.WriteLine();
Console.WriteLine("## Top-level .nes files");
Console.WriteLine();
Console.WriteLine(defaults.Table());
Console.WriteLine();
Console.WriteLine("## All images including variants and other formats");
Console.WriteLine();
Console.WriteLine(summary.Table());
return 0;

int Positive(int index, int fallback)
{
    if (index >= args.Length)
    {
        return fallback;
    }
    var value = int.Parse(args[index]);
    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
    return value;
}
