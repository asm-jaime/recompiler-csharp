namespace Retro.Modding;

public enum Direction { Unknown, None, Up, Down, Left, Right }
public readonly record struct Position(int X, int Y);
public readonly record struct Actor(int Slot, Direction Facing, Position Position);

public enum HorizontalAction { DecreaseX, IncreaseX }
public readonly record struct ActionChoice(int Slot, Position Entry, Position Other, HorizontalAction Original);

public abstract class Modifier
{
    public virtual void Before(uint original) { }
    public virtual uint Replace(uint original) => original;
    public virtual void After(uint result) { }
    public virtual long Add(uint original) => 0;
    public virtual long Multiply(uint original) => 1;
    public virtual HorizontalAction ChooseAction(ActionChoice choice) => choice.Original;
    public virtual bool CanCommitHorizontal(Actor actor, Position target) => true;
    public virtual bool CanEnterCell(Position current, Direction request) => true;
}

public enum Operation { Before, Replace, Add, Multiply, After, Restrict }
public sealed record Binding(string Id, string Target, Operation Operation, Modifier Modifier,
    int Priority = 0, string[]? Requires = null, string[]? Conflicts = null);
