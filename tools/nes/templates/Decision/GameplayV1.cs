using System;

public sealed class GameplayV1
{
    private readonly byte expected;
    private readonly byte replacement;

    public GameplayV1(string settings)
    {
        var parts = settings.Split(',');
        if (parts.Length != 2 || !byte.TryParse(parts[0], out expected) || !byte.TryParse(parts[1], out replacement))
        {
            throw new ArgumentException("Expected two decimal bytes separated by a comma.");
        }
    }

    public void BeforeInstruction(int frame, int pc, int offset, Span<byte> ram, Span<byte> registers)
    {
        if (registers[0] == expected)
        {
            registers[0] = replacement;
        }
    }
}
