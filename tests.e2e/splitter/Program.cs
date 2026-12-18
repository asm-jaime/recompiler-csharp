using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using NesRecompiler;
using NesRecompiler.Runtime;

if (args.Length is < 2 or > 5)
{
    Console.Error.WriteLine("Usage: Splitter MANIFEST.jsonl REPORT.jsonl [DATABASE.xml|- [BASELINE.jsonl [TARGETS.txt]]]");
    return 2;
}

CartridgeDatabase? database = null;
if (args.Length > 2 && args[2] != "-")
{
    using var xml = File.OpenRead(args[2]);
    database = new CartridgeDatabase(xml);
}
var json = JsonSerializerOptions.Web;
var before = new Dictionary<string, Result>();
if (args.Length > 3)
{
    foreach (var line in File.ReadLines(args[3]))
    {
        var row = JsonSerializer.Deserialize<Result>(line, json)!;
        before.Add(row.Key, row);
    }
}
var targets = new HashSet<string>();
if (args.Length > 4)
{
    targets.UnionWith(File.ReadLines(args[4]));
}
var seen = new HashSet<string>();
var splitter = new CartridgeSplitter();
using var output = new StreamWriter(File.Open(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
var dynamicParents = 0;
var dynamicChildren = 0;
var fallbackParents = 0;
var fallbackChildren = 0;
var unchanged = 0;
var changed = 0;
var unexpected = 0;
foreach (var line in File.ReadLines(args[0]))
{
    var task = JsonSerializer.Deserialize<Input>(line, json)!;
    var image = File.ReadAllBytes(task.Path);
    var key = Convert.ToHexString(SHA256.HashData(image));
    if (task.Key is not null && task.Key != key || !seen.Add(key))
    {
        throw new InvalidDataException($"Incorrect or duplicate image at row {seen.Count}.");
    }
    var watch = Stopwatch.StartNew();
    Result row;
    try
    {
        CartridgeLayout? layout = null;
        if (task.Database)
        {
            layout = database?.Find(image);
        }
        var result = splitter.Inspect(image, layout);
        var children = new List<Child>();
        foreach (var game in result.Games)
        {
            var cartridge = NromCartridge.FromINes(game);
            children.Add(new Child(cartridge.ImageSha256, cartridge.MapperNumber, cartridge.ProgramRom.Length,
                cartridge.CharacterRom.Length, cartridge.ResetVector));
        }
        if (result.FromController)
        {
            dynamicParents++;
            dynamicChildren += children.Count;
        }
        else if (children.Count > 0)
        {
            fallbackParents++;
            fallbackChildren += children.Count;
        }
        row = new Result(key, task.Database, result.FromController, result.Handoffs, result.Frames,
            result.Reason, "", children.ToArray(), watch.ElapsedMilliseconds);
    }
    catch (Exception error) when (error is InvalidDataException or NotSupportedException or InvalidOperationException)
    {
        row = new Result(key, task.Database, false, 0, 0, "", error.Message, [], watch.ElapsedMilliseconds);
    }
    if (Convert.ToHexString(SHA256.HashData(image)) != key)
    {
        throw new InvalidDataException($"Parent image changed at row {seen.Count}.");
    }
    output.WriteLine(JsonSerializer.Serialize(row, json));
    if (args.Length > 3)
    {
        if (!before.Remove(key, out var old) || row.Database != old.Database)
        {
            throw new InvalidDataException($"Missing baseline or mismatched database option at row {seen.Count}.");
        }
        if (old.Children.SequenceEqual(row.Children) && old.Error == row.Error)
        {
            unchanged++;
        }
        else
        {
            changed++;
            if (!targets.Remove(key))
            {
                unexpected++;
                Console.Error.WriteLine($"Changed row {seen.Count}, games {old.Children.Length} -> {row.Children.Length}.");
            }
        }
    }
    if (seen.Count % 10 == 0)
    {
        Console.WriteLine($"Checked {seen.Count}, controller {dynamicParents}, fallback {fallbackParents}, unexpected {unexpected}.");
    }
}
Console.WriteLine($"Checked {seen.Count}. Controller {dynamicParents} parents, {dynamicChildren} games. Fallback {fallbackParents} parents, {fallbackChildren} games.");
Console.WriteLine($"Unchanged {unchanged}, changed {changed}, unexpected {unexpected}, missing {before.Count}.");
if (before.Count != 0 || unexpected != 0 || targets.Except(seen).Any())
{
    return 1;
}
return 0;

internal sealed record Input(string Path, bool Database = false, string? Key = null);
internal sealed record Result(string Key, bool Database, bool FromController, int Handoffs, int Frames, string Reason,
    string Error, Child[] Children, long Milliseconds);
internal sealed record Child(string Key, int Mapper, int Prg, int Chr, int Reset);
