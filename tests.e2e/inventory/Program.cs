using System.Security.Cryptography;
using System.Text.Json;
using NesRecompiler;
using NesRecompiler.Cli;
using NesRecompiler.Runtime;

CartridgeDatabase? database = null;
if (args is [var path])
{
    using var xml = File.OpenRead(path);
    database = new CartridgeDatabase(xml);
}
var replies = Console.Out;
Console.SetOut(TextWriter.Null);
var inventory = new Inventory(database);
while (Console.ReadLine() is { } line)
{
    var request = JsonSerializer.Deserialize<Request>(line, JsonSerializerOptions.Web)!;
    var response = request switch
    {
        { Path: { } source } => inventory.Open(source, request.Database),
        { Output: { } output } => inventory.Generate(output, request.Slot),
        _ => throw new InvalidDataException("Expected an input path or a project directory.")
    };
    replies.WriteLine(JsonSerializer.Serialize(response, JsonSerializerOptions.Web));
}

internal sealed record Request(string? Path, bool Database, string? Output, int Slot);

internal sealed class Inventory(CartridgeDatabase? database)
{
    private readonly CartridgeSplitter splitter = new();
    private readonly NesPipeline pipeline = new();
    private CartridgeLayout? layout;
    private byte[] image = [];
    private byte[][] games = [];
    private bool ntsc;

    public object Open(string path, bool useDatabase)
    {
        image = File.ReadAllBytes(path);
        var key = Digest(image);
        layout = null;
        games = [];
        if (useDatabase)
        {
            ArgumentNullException.ThrowIfNull(database);
            layout = database.Find(image);
        }
        ntsc = pipeline.UsesNtsc(image, layout);
        try
        {
            var split = splitter.Inspect(image, layout);
            games = split.Games;
            var children = games.Select(Digest).ToArray();
            if (Digest(image) != key)
            {
                throw new IOException("The splitter changed the source image.");
            }
            return new { key, ntsc, layout, children, split.FromController, split.Handoffs, split.Frames, split.Reason, error = "" };
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or InvalidOperationException)
        {
            return new { key, ntsc, layout, children = Array.Empty<string>(), error = error.Message };
        }
    }

    public object Generate(string output, int slot)
    {
        byte[]? selection = null;
        var metadata = layout;
        if (games.Length > 0)
        {
            selection = games[slot - 1];
            metadata = null;
        }
        else if (slot != 0 || image.Length == 0)
        {
            throw new InvalidDataException("Unexpected slot number.");
        }
        if (Directory.Exists(output))
        {
            throw new IOException("Project directory already exists.");
        }
        NromCartridge? cartridge = null;
        try
        {
            cartridge = NromCartridge.FromImage(selection ?? image, metadata);
            var files = new Dictionary<string, string>
            {
                ["RecompiledProgram.cs"] = pipeline.CompileFullGame(cartridge)
            };
            new GameProject(true, ntsc).Write(output, selection, cartridge, metadata, files);
            return new
            {
                key = cartridge.ImageSha256, mapper = cartridge.MapperNumber, cartridge.Submapper,
                prg = cartridge.ProgramRom.Length, chr = cartridge.CharacterRom.Length,
                reset = cartridge.ResetVector, load = true, generate = true, error = ""
            };
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or InvalidOperationException
            or FormatException or OverflowException or ArgumentException)
        {
            return new { load = cartridge is not null, generate = false, error = error.Message };
        }
    }

    private string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
