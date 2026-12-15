using Retro.Modding;

namespace SharedRecovery.Tests;

public sealed class ModifierTests
{
    [Test]
    public void typed_modifiers_should_compose_amounts_and_restrict_only_original_horizontal_commits()
    {
        // Arrange
        const string stride = "stride/1";
        const string horizontal = "horizontal/1";
        var boundary = new Boundary();
        var plan = new ModPlan([
            new Binding("double", stride, Operation.Multiply, new Double()),
            new Binding("limit", horizontal, Operation.Restrict, boundary),
            new Binding("extra", stride, Operation.Add, new Extra()),
            new Binding("allow", horizontal, Operation.Restrict, new AlwaysAllow())
        ]);
        var actor = new Actor(3, Direction.Right, new Position(5, 4));
        var target = new Position(6, 4);
        var evaluations = 0;
        bool Original(bool allowed)
        {
            evaluations++;
            return allowed;
        }

        // Act
        var amount = plan.Amount(stride, 2, byte.MaxValue);
        var denied = plan.CanCommitHorizontal(horizontal, actor, target, Original(true));
        var blocked = plan.CanCommitHorizontal(horizontal, actor with { Slot = 2 }, target, Original(false));
        var independent = plan.CanCommitHorizontal(horizontal, actor with { Slot = 2 }, target, Original(true));

        // Assert
        Assert.That(amount, Is.EqualTo(6));
        Assert.That(plan.Amount(stride, uint.MaxValue, uint.MaxValue), Is.EqualTo(uint.MaxValue));
        Assert.That(plan.Amount("unrelated/1", 2, 255), Is.EqualTo(2));
        Assert.That(denied, Is.False);
        Assert.That(blocked, Is.False);
        Assert.That(independent, Is.True);
        Assert.That(evaluations, Is.EqualTo(3));
        Assert.That(boundary.Calls, Is.EqualTo(2));
        Assert.That(typeof(Modifier).Assembly.GetReferencedAssemblies().All(name => name.Name!.StartsWith("System.")), Is.True);
    }

    private sealed class Extra : Modifier
    {
        public override long Add(uint original) => 1;
    }

    private sealed class Double : Modifier
    {
        public override long Multiply(uint original) => 2;
    }

    private sealed class AlwaysAllow : Modifier
    {
        public override bool CanCommitHorizontal(Actor actor, Position target) => true;
    }

    private sealed class Boundary : Modifier
    {
        public int Calls { get; private set; }

        public override bool CanCommitHorizontal(Actor actor, Position target)
        {
            Calls++;
            if (actor.Slot == 3 && actor.Facing == Direction.Right && actor.Position.X <= 5 && target.X > 5)
            {
                return false;
            }
            return base.CanCommitHorizontal(actor, target) && base.CanCommitHorizontal(actor, target);
        }
    }
}
