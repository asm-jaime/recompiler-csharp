namespace Ps1Recompiler.Runtime.Disc;

public sealed class DiscImageFactory
{
    public IDiscImage Open(string path)
    {
        if (Path.GetExtension(path).Equals(".cue", StringComparison.OrdinalIgnoreCase))
        {
            return new CueSheet().Open(path);
        }

        var stream = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[8];
        stream.ReadAtLeast(signature, signature.Length, false);
        stream.Position = 0;
        if (signature.SequenceEqual("MComprHD"u8))
        {
            return new ChdDisc(stream);
        }

        return new RawDisc(stream);
    }
}
