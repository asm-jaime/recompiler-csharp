using GenesisRecompiler.Discovery;

namespace NesRecompiler.Cli;

internal sealed class TargetSelection
{
    private const string Help = "Use --target nes or --target genesis before the image path.";

    public (bool Genesis, string[] Arguments) Resolve(string[] arguments)
    {
        string? requested = null;
        if (arguments is ["--target", var target, .. var remaining])
        {
            if (target is not ("nes" or "genesis"))
            {
                throw new ArgumentException(Help);
            }
            requested = target;
            arguments = remaining;
        }
        if (requested == "genesis" && arguments is ["--help" or "--version" or "analyze" or "find-readers" or
            "find-writers" or "inspect-routine", ..])
        {
            return (true, arguments);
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
            return (false, arguments);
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
        return (true, arguments);
    }
}
