using Ps1Recompiler.Discovery;

namespace Ps1Recompiler;

public sealed class SourceNames
{
    private readonly Dictionary<uint, string> fields = [];
    private readonly HashSet<uint> functions = [];

    public SourceNames()
    {
    }

    public SourceNames(ProgramMap program, ProgramData data)
    {
        functions.UnionWith(program.Functions);
        foreach (var group in data.Groups)
        {
            foreach (var field in group.Fields)
            {
                fields.Add(field.Address, $"{Group(group)}.{Field(field.Address, field.Width)}");
            }
        }

        foreach (var field in data.Loose)
        {
            fields.Add(field.Address, $"Ram.{Field(field.Address, field.Width)}");
        }
    }

    public string Group(FieldGroup group)
    {
        return $"Group{group.Fields[0].Address:X8}";
    }

    public string Field(uint address, int width)
    {
        return width switch
        {
            1 => $"Byte{address:X8}",
            2 => $"Half{address:X8}",
            _ => $"Word{address:X8}"
        };
    }

    public string Data(uint address)
    {
        return fields.GetValueOrDefault(address) ?? $"0x{address:X}u";
    }

    public string Code(uint address)
    {
        if (functions.Contains(address))
        {
            return $"Functions.Function{address:X8}";
        }

        return $"0x{address:X8}u";
    }
}
