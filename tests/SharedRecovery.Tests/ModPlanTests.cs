using Retro.Modding;

namespace SharedRecovery.Tests;

public sealed class ModPlanTests
{
    [Test]
    public void mod_plan_should_validate_dependencies_and_order_overrides_before_callbacks_run()
    {
        // Arrange
        const string target = "speed/1";
        var events = new List<string>();
        Binding Watch(string id, Operation operation, int priority = 0) =>
            new(id, target, operation, new Observer(id, events), priority);
        var start = Watch("start", Operation.Before);
        var second = Watch("second", Operation.Before, -1) with { Requires = ["start"] };
        var first = Watch("first", Operation.Before);
        var end = Watch("end", Operation.After);
        var fast = new Binding("fast", target, Operation.Replace, new Speed(8));
        var slow = new Binding("slow", target, Operation.Replace, new Speed(3));
        Binding[] bindings = [end, first, slow, fast, start, second];
        var winners = new Dictionary<string, string> { [target] = "slow" };

        // Act
        var conflict = Assert.Throws<InvalidDataException>(() => new ModPlan(bindings));
        var missing = Assert.Throws<InvalidDataException>(() => new ModPlan([second]));
        var cycle = Assert.Throws<InvalidDataException>(() => new ModPlan([second, start with { Requires = ["second"] }]));
        var duplicate = Assert.Throws<InvalidDataException>(() => new ModPlan([end, end]));
        var incompatible = Assert.Throws<InvalidDataException>(() =>
            new ModPlan([start, first with { Conflicts = ["start"] }]));
        var selected = new ModPlan(bindings, winners).Amount(target, 2, 255);
        var reversed = new ModPlan(bindings.Reverse(), winners).Amount(target, 2, 255);

        // Assert
        Assert.That(conflict!.Message, Does.Contain("slow").And.Contain("fast").And.Contain(target).And.Contain("select"));
        Assert.That(missing!.Message, Does.Contain("second").And.Contain("start").And.Contain(target));
        Assert.That(cycle!.Message, Does.Contain("cycle").And.Contain("start").And.Contain("second"));
        Assert.That(duplicate!.Message, Does.Contain("duplicate").And.Contain("end"));
        Assert.That(incompatible!.Message, Does.Contain("first").And.Contain("start").And.Contain(target));
        Assert.That(selected, Is.EqualTo(3));
        Assert.That(reversed, Is.EqualTo(selected));
        string[] once = ["first 2", "start 2", "second 2", "end 3"];
        Assert.That(events, Is.EqualTo(once.Concat(once)));
    }

    private sealed class Speed(uint value) : Modifier
    {
        public override uint Replace(uint original) => value;
    }

    private sealed class Observer(string name, List<string> events) : Modifier
    {
        public override void Before(uint original) => events.Add($"{name} {original}");
        public override void After(uint result) => events.Add($"{name} {result}");
    }
}
