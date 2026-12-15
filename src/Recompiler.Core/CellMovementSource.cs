namespace Recompiler.Core;

public sealed class CellMovementSource(string name, int size, int center)
{
    public string Write() => $$"""
        namespace Recovered.{{name}};

        public enum Direction { None, Up, Down, Left, Right, Unknown }
        public enum Outcome { Idle, Blocked, Committed }

        public readonly record struct Position(byte Column, byte OffsetX, byte Row, byte OffsetY)
        {
            public const int CellSize = {{size}};
            public int X => Column * CellSize + OffsetX;
            public int Y => Row * CellSize + OffsetY;
        }

        public readonly record struct Step(Position Before, Direction Request, Outcome Outcome, Position After)
        {
            public bool Blocked => Outcome == Outcome.Blocked;
        }

        public sealed partial class Movement
        {
            private const int Center = {{center}};
            public System.Func<Position, Direction, bool>? Permit { private get; set; }

            public Step Update(Position before, Direction request, System.Func<bool> blocked)
            {
                if (request == Direction.None)
                {
                    return new Step(before, request, Outcome.Idle, before);
                }
                var check = NeedsCheck(before, request);
                if (check && !CanMove(before, request, blocked()))
                {
                    return new Step(before, request, Outcome.Blocked, before);
                }
                return new Step(before, request, Outcome.Committed, Propose(before, request));
            }

            public bool CanMove(bool blocked) => !blocked;

            public bool CanMove(Position current, Direction request, bool blocked)
            {
                return CanMove(blocked) && (Permit?.Invoke(current, request) ?? true);
            }

            public bool NeedsCheck(Position position, Direction request) => request switch
            {
                Direction.Right => position.OffsetX >= Center,
                Direction.Left => position.OffsetX <= Center,
                Direction.Down => position.OffsetY >= Center,
                Direction.Up => position.OffsetY <= Center,
                _ => false
            };

            public Position Propose(Position position, Direction request)
            {
                if (request == Direction.None)
                {
                    return position;
                }
                var horizontal = request is Direction.Right or Direction.Left;
                var delta = request switch
                {
                    Direction.Right or Direction.Down => 1,
                    Direction.Left or Direction.Up => -1,
                    _ => throw new System.ArgumentOutOfRangeException(nameof(request))
                };
                var x = position.OffsetX;
                var y = position.OffsetY;
                if (horizontal)
                {
                    var (column, offset) = Advance(position.Column, x, delta);
                    if (NeedsCheck(position, request))
                    {
                        y = Align(y);
                    }
                    return new Position(column, offset, position.Row, y);
                }

                var (row, next) = Advance(position.Row, y, delta);
                if (NeedsCheck(position, request))
                {
                    x = Align(x);
                }
                return new Position(position.Column, x, row, next);
            }

            private byte Align(byte offset) => (byte)(offset + System.Math.Sign(Center - offset));

            private (byte Cell, byte Offset) Advance(byte cell, byte offset, int delta)
            {
                var next = offset + delta;
                if (next < 0)
                {
                    return (unchecked((byte)(cell - 1)), Position.CellSize - 1);
                }
                if (next == Position.CellSize)
                {
                    return (unchecked((byte)(cell + 1)), 0);
                }
                return (cell, (byte)next);
            }
        }
        """;
}
