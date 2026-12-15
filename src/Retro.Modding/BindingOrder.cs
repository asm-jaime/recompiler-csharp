namespace Retro.Modding;

internal sealed class BindingOrder
{
    public IEnumerable<Binding> Resolve(IEnumerable<Binding> bindings, IReadOnlyDictionary<string, string>? winners)
    {
        var pending = new Dictionary<string, Binding>(StringComparer.Ordinal);
        foreach (var binding in bindings.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            if (!pending.TryAdd(binding.Id, binding))
            {
                throw new InvalidDataException($"Mod {binding.Id} has a duplicate ID on {binding.Target}. Remove one copy.");
            }
        }
        var replacements = pending.Values.Where(binding => binding.Operation == Operation.Replace)
            .ToLookup(binding => binding.Target);
        foreach (var group in replacements)
        {
            var winner = winners?.GetValueOrDefault(group.Key);
            if (winner is null && group.Count() == 1)
            {
                continue;
            }
            if (group.All(binding => binding.Id != winner))
            {
                var candidates = string.Join(", ", group.Select(binding => binding.Id));
                throw new InvalidDataException($"Conflicting replacements for {group.Key} ({candidates}). Please select one ID.");
            }
            foreach (var other in group.Where(binding => binding.Id != winner))
            {
                pending.Remove(other.Id);
            }
        }
        foreach (var binding in pending.Values)
        {
            foreach (var required in binding.Requires ?? [])
            {
                if (!pending.ContainsKey(required))
                {
                    throw new InvalidDataException($"Mod {binding.Id} on {binding.Target} requires {required}. Install or select it.");
                }
            }
            foreach (var conflict in binding.Conflicts ?? [])
            {
                if (pending.ContainsKey(conflict))
                {
                    throw new InvalidDataException($"Mod {binding.Id} on {binding.Target} conflicts with {conflict}. Remove one.");
                }
            }
        }
        while (pending.Count > 0)
        {
            var ready = pending.Values.Where(binding => !(binding.Requires ?? []).Any(pending.ContainsKey))
                .OrderBy(binding => binding.Priority).ThenBy(binding => binding.Id, StringComparer.Ordinal).FirstOrDefault();
            if (ready is null)
            {
                var waiting = pending.Values.Select(binding => $"{binding.Id} on {binding.Target}");
                throw new InvalidDataException($"Dependency cycle blocking {string.Join(", ", waiting)}. Remove a dependency.");
            }
            pending.Remove(ready.Id);
            yield return ready;
        }
    }
}
