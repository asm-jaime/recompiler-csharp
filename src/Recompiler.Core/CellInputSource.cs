namespace Recompiler.Core;

public sealed class CellInputSource(string name)
{
    public string Write(IEnumerable<Direction> order)
    {
        var directions = order.Select(direction => $$"""
                    if ({{direction}})
                    {
                        yield return Direction.{{direction}};
                    }
            """);
        return $$"""
            using System;
            using System.Collections.Generic;

            namespace Recovered.{{name}};

            public readonly record struct Requests(bool Up, bool Down, bool Left, bool Right)
            {
                public bool Idle => !Up && !Down && !Left && !Right;

                public IEnumerable<Direction> InOrder()
                {
            {{string.Join("\n", directions)}}
                }
            }

            public sealed partial class Movement
            {
                public Step[] Run(Position position, Requests requests, Func<Position, Direction, bool> blocked)
                {
                    if (requests.Idle)
                    {
                        return [new Step(position, Direction.None, Outcome.Idle, position)];
                    }

                    var steps = new List<Step>();
                    foreach (var direction in requests.InOrder())
                    {
                        var step = Update(position, direction, () => blocked(position, direction));
                        steps.Add(step);
                        position = step.After;
                    }
                    return steps.ToArray();
                }
            }
            """;
    }
}
