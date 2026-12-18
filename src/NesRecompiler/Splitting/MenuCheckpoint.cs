using System.Reflection;
using NesRecompiler.Runtime;

namespace NesRecompiler.Splitting;

internal sealed class MenuCheckpoint
{
    private readonly List<Action> restore = [];

    public MenuCheckpoint(DendyConsole console) => Capture(console, new HashSet<object>(ReferenceEqualityComparer.Instance));

    public MenuCheckpoint(CartridgeMapper mapper) => Capture(mapper, new HashSet<object>(ReferenceEqualityComparer.Instance));

    public void Restore()
    {
        foreach (var reset in restore)
        {
            reset();
        }
    }

    private void Capture(object? component, HashSet<object> visited)
    {
        if (component is null or NromCartridge or GraphicsOverrides ||
            component.GetType().Assembly != typeof(DendyConsole).Assembly || !visited.Add(component))
        {
            return;
        }
        const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var type = component.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(fields))
            {
                var value = field.GetValue(component);
                if (value is Array array)
                {
                    SaveArray(component, array, visited);
                }
                else if (field.FieldType.IsValueType)
                {
                    if (!field.IsInitOnly)
                    {
                        restore.Add(() => field.SetValue(component, value));
                    }
                }
                else
                {
                    Capture(value, visited);
                }
            }
        }
    }

    private void SaveArray(object owner, Array data, HashSet<object> visited)
    {
        if (!data.GetType().GetElementType()!.IsValueType)
        {
            foreach (var element in data)
            {
                Capture(element, visited);
            }
            return;
        }
        if (owner is PictureUnit picture && data is byte[] bytes && picture.Patterns.Overlaps(bytes))
        {
            var start = picture.CharacterRomLength;
            var saved = bytes[start..];
            restore.Add(() => saved.CopyTo(bytes, start));
            return;
        }
        var copy = (Array)data.Clone();
        restore.Add(() => copy.CopyTo(data, 0));
    }
}
