using System.Numerics;

namespace Retro.Modding;

public sealed class ModPlan(IEnumerable<Binding> bindings, IReadOnlyDictionary<string, string>? winners = null,
    TextWriter? diagnostics = null)
{
    private readonly ILookup<(string, Operation), Binding> operations =
        new BindingOrder().Resolve(bindings, winners).ToLookup(binding => (binding.Target, binding.Operation));

    private readonly HashSet<string> disabled = [];

    private T Invoke<T>(Binding binding, Func<Modifier, T> callback, T fallback)
    {
        if (!disabled.Contains(binding.Id))
        {
            try
            {
                return callback(binding.Modifier);
            }
            catch (Exception error)
            {
                disabled.Add(binding.Id);
                (diagnostics ?? Console.Error).WriteLine($"Disabled mod {binding.Id} on {binding.Target}. {error.Message}");
            }
        }
        return fallback;
    }

    private void Notify(Binding binding, Action<Modifier> callback)
    {
        Invoke(binding, modifier =>
        {
            callback(modifier);
            return true;
        }, false);
    }

    public uint Amount(string target, uint original, uint maximum)
    {
        foreach (var binding in operations[(target, Operation.Before)])
        {
            Notify(binding, modifier => modifier.Before(original));
        }
        BigInteger result = original;
        foreach (var binding in operations[(target, Operation.Replace)])
        {
            result = Invoke(binding, modifier => modifier.Replace(original), original);
        }
        foreach (var binding in operations[(target, Operation.Add)])
        {
            result += Invoke(binding, modifier => modifier.Add(original), 0L);
        }
        foreach (var binding in operations[(target, Operation.Multiply)])
        {
            result *= Invoke(binding, modifier => modifier.Multiply(original), 1L);
        }
        var bounded = (uint)BigInteger.Clamp(result, 0, maximum);
        foreach (var binding in operations[(target, Operation.After)])
        {
            Notify(binding, modifier => modifier.After(bounded));
        }
        return bounded;
    }

    public bool Restricts(string target) => operations.Contains((target, Operation.Restrict));

    public bool CanCommitHorizontal(string target, Actor actor, Position proposal, bool originalAllowed)
    {
        if (!originalAllowed)
        {
            return false;
        }
        foreach (var binding in operations[(target, Operation.Restrict)])
        {
            if (!Invoke(binding, modifier => modifier.CanCommitHorizontal(actor, proposal), true))
            {
                return false;
            }
        }
        return true;
    }
}
