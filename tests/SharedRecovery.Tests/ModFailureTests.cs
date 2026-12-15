using Retro.Modding;

namespace SharedRecovery.Tests;

public sealed class ModFailureTests
{
    [Test]
    public void throwing_modifier_should_report_once_and_preserve_other_contributions()
    {
        // Arrange
        var report = new StringWriter();
        var plan = new ModPlan([
            new Binding("broken", "stride/1", Operation.Add, new Throwing()),
            new Binding("extra", "stride/1", Operation.Add, new Extra()),
            new Binding("boundary", "walk/1", Operation.Restrict, new Throwing())
        ], diagnostics: report);
        var actor = new Actor(1, Direction.Left, new Position(3, 4));

        // Act
        var first = plan.Amount("stride/1", 3, 255);
        var second = plan.Amount("stride/1", 7, 255);
        var allowed = plan.CanCommitHorizontal("walk/1", actor, new Position(2, 4), true);
        var blocked = plan.CanCommitHorizontal("walk/1", actor, new Position(2, 4), false);

        // Assert
        Assert.That(first, Is.EqualTo(4));
        Assert.That(second, Is.EqualTo(8));
        Assert.That(allowed, Is.True);
        Assert.That(blocked, Is.False);
        var messages = report.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.That(messages.Length, Is.EqualTo(2));
        Assert.That(messages[0], Does.Contain("broken").And.Contain("stride/1").And.Contain("overflow"));
        Assert.That(messages[1], Does.Contain("boundary").And.Contain("walk/1").And.Contain("missing"));
    }

    private sealed class Throwing : Modifier
    {
        public override long Add(uint original) => throw new ArithmeticException("overflow");

        public override bool CanCommitHorizontal(Actor actor, Position target) => throw new InvalidOperationException("missing");
    }

    private sealed class Extra : Modifier
    {
        public override long Add(uint original) => 1;
    }
}
