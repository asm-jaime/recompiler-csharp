using System.Text;
using Ps1Recompiler.Runtime;

namespace Ps1Recompiler.Host;

public sealed record BiosImage(string Name, byte[] Contents);

public sealed class BiosLocator
{
    private const string BundledResource = "openbios.bin";

    public string Region(string bootPath)
    {
        var name = Path.GetFileName(bootPath).ToUpperInvariant();
        if (name.Length < 4)
        {
            return "A";
        }

        return name[2] switch
        {
            'P' or 'J' => "I",
            'E' => "E",
            _ => "A"
        };
    }

    public BiosImage Load(string? requested, string region)
    {
        if (requested is null)
        {
            return new BiosImage("OpenBIOS", ReadBundled());
        }

        var path = Find(requested, region);
        return new BiosImage(path, File.ReadAllBytes(path));
    }

    private byte[] ReadBundled()
    {
        using var stream = typeof(BiosLocator).Assembly.GetManifestResourceStream(BundledResource) ?? throw new FileNotFoundException("This build does not contain OpenBIOS. Pass --bios FILE.");
        var contents = new byte[stream.Length];
        stream.ReadExactly(contents);
        return contents;
    }

    private string Find(string requested, string region)
    {
        if (File.Exists(requested))
        {
            return requested;
        }

        if (!Directory.Exists(requested))
        {
            throw new FileNotFoundException($"No BIOS file or folder at {requested}.");
        }

        string? fallback = null;
        foreach (var path in Directory.EnumerateFiles(requested).Order(StringComparer.Ordinal))
        {
            if (new FileInfo(path).Length != Ps1Console.BiosSize || ReadRegion(path) is not { } found)
            {
                continue;
            }

            if (found == region)
            {
                return path;
            }

            fallback ??= path;
        }

        return fallback ?? throw new FileNotFoundException($"No 512 KiB PlayStation BIOS in {requested}.");
    }

    private string? ReadRegion(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var start = text.LastIndexOf("System ROM Version", StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = text.IndexOfAny(['\0', '\n', '\r'], start);
        return text[end - 1] switch
        {
            'J' => "I",
            'E' => "E",
            _ => "A"
        };
    }
}
