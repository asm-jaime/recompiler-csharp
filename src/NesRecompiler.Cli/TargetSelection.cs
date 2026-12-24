using GenesisRecompiler.Discovery;

namespace NesRecompiler.Cli;

internal enum RecompileTarget
{
    Nes,
    Genesis,
    Ps1
}

internal sealed class TargetSelection
{
    private const string Help = "Use --target nes, --target genesis or --target ps1 before the image path.";

    public (RecompileTarget Target, string[] Arguments) Resolve(string[] arguments)
    {
        string? requested = null;
        if (arguments is ["--target", var target, .. var remaining])
        {
            if (target is not ("nes" or "genesis" or "ps1"))
            {
                throw new ArgumentException(Help);
            }
            requested = target;
            arguments = remaining;
        }
        if (requested == "genesis" && arguments is ["--help" or "--version" or "analyze" or "find-readers" or
            "find-writers" or "inspect-routine", ..])
        {
            return (RecompileTarget.Genesis, arguments);
        }
        if (requested == "ps1" || requested is null && arguments is [var candidate, _, ..] && IsDisc(candidate))
        {
            return (RecompileTarget.Ps1, arguments);
        }
        if (arguments.Length < 2)
        {
            throw new ArgumentException($"Expected an image and output directory. {Help}");
        }

        var image = File.ReadAllBytes(arguments[0]);
        var nes = image.AsSpan().StartsWith("NES\x1A"u8);
        var genesis = image.Length >= 0x104 && image.AsSpan(0x100).StartsWith("SEGA"u8);
        if (requested is null && nes == genesis)
        {
            var reason = nes switch { true => "Ambiguous image headers.", false => "Unrecognized image header." };
            throw new ArgumentException($"{reason} {Help}");
        }
        if (requested == "nes" || requested is null && nes)
        {
            return (RecompileTarget.Nes, arguments);
        }
        var rom = new RomImage(image);
        if (!rom.IsCodeAddress(rom.ReadLong(4) & RomImage.AddressMask))
        {
            throw new InvalidDataException("Genesis reset vector must point to aligned code inside the image.");
        }
        if (Directory.Exists(arguments[1]) && Directory.EnumerateFileSystemEntries(arguments[1]).Any())
        {
            throw new IOException($"Output directory must be empty to preserve edits. Choose another directory: {arguments[1]}");
        }
        return (RecompileTarget.Genesis, arguments);
    }

    private bool IsDisc(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        if (Path.GetExtension(path).Equals(".cue", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        using var stream = File.OpenRead(path);
        var start = new byte[16];
        stream.ReadAtLeast(start, start.Length, false);
        ReadOnlySpan<byte> sync = [0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 0];
        if (start.AsSpan().StartsWith("MComprHD"u8) || start.AsSpan().StartsWith(sync))
        {
            return true;
        }
        if (stream.Length < 0x8800)
        {
            return false;
        }

        stream.Position = 0x8001;
        stream.ReadExactly(start, 0, 5);
        return start.AsSpan().StartsWith("CD001"u8);
    }
}
