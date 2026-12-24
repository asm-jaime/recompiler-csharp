using System.Linq.Expressions;
using Ps1Recompiler.Discovery;
using Ps1Recompiler.Runtime.Processor;

namespace Ps1Recompiler;

public sealed record Region(uint Address, int Length, int Cost, IReadOnlyList<uint> Blocks, bool Loops, string Name, IReadOnlyList<string> Lines);

public sealed class RegionWriter(ProgramMap program, SourceNames names, IReadOnlyDictionary<uint, string> amounts)
{
    private const int MaximumWords = 256;
    private readonly BlockBuilder builder = new() { Amounts = amounts };
    private readonly BlockWriter writer = new(names);
    private readonly Dictionary<uint, BlockPlan> plans = [];
    private readonly HashSet<uint> heads = [];
    private readonly HashSet<uint> added = [];
    private Shape shape = null!;
    private bool single;

    public IReadOnlyList<Region> Write(uint function, IReadOnlyList<BasicBlock> blocks)
    {
        var nodes = blocks.Select(block => block.Address).ToHashSet();
        plans.Clear();
        heads.Clear();
        heads.UnionWith(nodes.Where(program.Entries.Contains));
        heads.Add(function);
        while (true)
        {
            FindHeads(nodes);
            added.Clear();
            var regions = heads.Order().Select(head => Write(function, head, nodes)).ToArray();
            if (added.Count == 0)
            {
                return regions;
            }

            heads.UnionWith(added);
        }
    }

    private void FindHeads(HashSet<uint> nodes)
    {
        int before;
        do
        {
            before = heads.Count;
            var owners = new Dictionary<uint, uint>();
            foreach (var head in heads.Order().ToArray())
            {
                Visit(head, nodes, owners);
            }

            if (before == heads.Count)
            {
                heads.UnionWith(nodes.Except(owners.Keys).Order().Take(1));
            }
        }
        while (heads.Count != before);
    }

    private void Visit(uint head, HashSet<uint> nodes, Dictionary<uint, uint> owners)
    {
        var open = new HashSet<uint>();
        var pending = new Stack<(uint Address, bool Done)>([(head, false)]);
        while (pending.TryPop(out var step))
        {
            if (step.Done)
            {
                open.Remove(step.Address);
                continue;
            }

            if (owners.TryGetValue(step.Address, out var owner))
            {
                if (owner != head || open.Contains(step.Address))
                {
                    heads.Add(step.Address);
                }

                continue;
            }

            owners.Add(step.Address, head);
            open.Add(step.Address);
            pending.Push((step.Address, true));
            foreach (var next in program.Blocks[step.Address].Successors.Where(next => nodes.Contains(next) && !heads.Contains(next)))
            {
                if (next < head || !IsSolid(head, program.Blocks[next].End))
                {
                    heads.Add(next);
                    continue;
                }

                pending.Push((next, false));
            }
        }
    }

    private bool IsSolid(uint start, uint end)
    {
        if (end - start > MaximumWords * 4)
        {
            return false;
        }

        while (start < end)
        {
            if (!program.Image.Contains(start))
            {
                return false;
            }

            start += 4;
        }

        return true;
    }

    private Region Write(uint function, uint head, HashSet<uint> nodes)
    {
        shape = new Shape(program, head, next => nodes.Contains(next) && !heads.Contains(next));
        added.UnionWith(shape.Refused);
        single = shape.Order.Count == 1 && !shape.Loops;
        writer.Start();
        var lines = new List<string>();
        var kind = "Step";
        if (shape.Loops)
        {
            kind = "Loop";
            var body = Emit(head, head, 0, true, false);
            if (body.Falls)
            {
                body.Lines.AddRange(Pause().SkipLast(1));
            }

            lines.Add("while (true)");
            lines.AddRange(Braces(body.Lines));
            if (shape.Exit is { } exit)
            {
                lines.Add("");
                lines.AddRange(Emit(exit, null, 0, false, false).Lines);
            }
        }
        else
        {
            lines = Emit(head, null, 0, false, false).Lines;
        }

        if (head == function)
        {
            kind = "Function";
        }

        var cost = 0;
        if (single)
        {
            cost = Plan(head).Cost;
        }

        var end = shape.Order.Max(address => program.Blocks[address].End);
        return new Region(head, (int)(end - head) / 4, cost, shape.Order, shape.Loops, $"{kind}{head:X8}", lines);
    }

    private (List<string> Lines, bool Falls) Emit(uint address, uint? follow, int cost, bool looping, bool choosing)
    {
        var plan = Plan(address);
        var next = writer.Statements(plan, out var lines);
        var block = program.Blocks[address];
        cost += plan.Cost;
        var merges = shape.Merges(address);
        if (merges.Count == 0 && block.Ending == Ending.Next && next is ConstantExpression)
        {
            var edge = Edge(block.Successors[0], follow, cost, looping, choosing);
            lines.AddRange(edge.Lines);
            return (lines, edge.Falls);
        }

        var spent = Spend(cost);
        if (next is ConditionalExpression choice && block.Ending == Ending.Choice)
        {
            lines.AddRange(spent);
            var inner = merges.Cast<uint?>().FirstOrDefault() ?? follow;
            var yes = Edge(block.Successors[0], inner, 0, looping, choosing);
            var no = Edge(block.Successors[1], inner, 0, looping, choosing);
            var falls = Choose(lines, choice.Test, yes, no);
            return Continue(lines, falls, merges, follow, looping, choosing);
        }

        if (block.Ending == Ending.Table)
        {
            lines.AddRange(spent);
            var inner = merges.Cast<uint?>().FirstOrDefault() ?? follow;
            var arms = new List<string>();
            foreach (var target in block.Successors.Where(target => shape.Contains(target) || target == follow))
            {
                var arm = Edge(target, inner, 0, looping, true);
                if (arm.Falls)
                {
                    arm.Lines.Add("break;");
                }

                arms.Add($"case 0x{target:X8}u:");
                arms.AddRange(arm.Lines.Select(Indent));
            }

            if (arms.Count == 0)
            {
                lines.AddRange(writer.Leave(next));
                return (lines, false);
            }

            arms.Add("default:");
            arms.Add($"    return {writer.Target(next)};");
            lines.Add($"switch ({writer.Value(next)})");
            lines.AddRange(Braces(arms));
            return Continue(lines, arms.Contains("    break;"), merges, follow, looping, choosing);
        }

        lines.AddRange(spent);
        lines.AddRange(writer.Leave(next));
        return (lines, false);
    }

    private (List<string> Lines, bool Falls) Continue(List<string> lines, bool falls, IReadOnlyList<uint> merges, uint? follow, bool looping, bool choosing)
    {
        for (var index = 0; index < merges.Count; index++)
        {
            var after = follow;
            if (index + 1 < merges.Count)
            {
                after = merges[index + 1];
            }

            if (lines.Count > 0)
            {
                lines.Add("");
            }

            var rest = Emit(merges[index], after, 0, looping, choosing);
            lines.AddRange(rest.Lines);
            falls = rest.Falls;
        }

        return (lines, falls);
    }

    private bool Choose(List<string> lines, Expression test, (List<string> Lines, bool Falls) yes, (List<string> Lines, bool Falls) no)
    {
        if (yes.Lines.Count == 0 && no.Lines.Count == 0)
        {
            return true;
        }

        var condition = writer.Value(test);
        if (yes.Lines.Count == 0 || yes.Falls && !no.Falls)
        {
            condition = writer.Opposite(test);
            (yes, no) = (no, yes);
        }

        lines.Add($"if ({condition})");
        lines.AddRange(Braces(yes.Lines));
        if (no.Lines.Count > 0 && yes.Falls)
        {
            lines.Add("else");
            lines.AddRange(Braces(no.Lines));
        }
        else if (no.Lines.Count > 0)
        {
            lines.Add("");
            lines.AddRange(no.Lines);
        }

        return yes.Falls || no.Falls;
    }

    private (List<string> Lines, bool Falls) Edge(uint target, uint? follow, int cost, bool looping, bool choosing)
    {
        var lines = Spend(cost).ToList();
        if (target == follow)
        {
            return (lines, true);
        }

        if (target == shape.Head && looping)
        {
            lines.AddRange(Pause());
            lines.Add("continue;");
            return (lines, false);
        }

        if (target == shape.Exit && looping && !choosing)
        {
            lines.Add("break;");
            return (lines, false);
        }

        if (shape.Contains(target) && target != shape.Head)
        {
            if (shape.EntryCount(target) == 1 && target != shape.Exit)
            {
                return Emit(target, follow, cost, looping, choosing);
            }

            added.Add(target);
        }

        lines.Add($"return {names.Code(target)};");
        return (lines, false);
    }

    private IEnumerable<string> Pause()
    {
        return ["if (cpu.MustLeave)", "{", $"    return {names.Code(shape.Head)};", "}", ""];
    }

    private IEnumerable<string> Spend(int cost)
    {
        if (single || cost == 0)
        {
            return [];
        }

        return [$"cpu.Spend({cost});"];
    }

    private IEnumerable<string> Braces(IEnumerable<string> lines)
    {
        return lines.Select(Indent).Prepend("{").Append("}");
    }

    private string Indent(string line)
    {
        if (line.Length == 0)
        {
            return line;
        }

        return $"    {line}";
    }

    private BlockPlan Plan(uint address)
    {
        if (!plans.TryGetValue(address, out var plan))
        {
            plan = builder.Build(address, program.Image.ReadWord, program.Blocks[address].Limit);
            plans.Add(address, plan);
        }

        return plan;
    }
}
