namespace NesRecompiler.Runtime;

public sealed class GraphicsOverrides
{
    private readonly byte[] replacements = new byte[32 * 64];

    public GraphicsOverrides()
    {
        for (var index = 0; index < replacements.Length; index++)
        {
            replacements[index] = (byte)(index & 63);
        }
    }

    public byte[]? Sprites { get; set; }
    public byte[]? Backgrounds { get; set; }

    public void Map(int slot, int original, byte replacement)
    {
        replacements[slot * 64 + original] = replacement;
    }

    public byte Color(int slot, byte original) => replacements[slot * 64 + original];
}
