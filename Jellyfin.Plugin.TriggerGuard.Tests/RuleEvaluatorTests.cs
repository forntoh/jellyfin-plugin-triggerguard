using Xunit;

namespace Jellyfin.Plugin.TriggerGuard.Tests;

public sealed class RuleEvaluatorTests
{
    [Theory]
    [InlineData(3, 1, 4, 75, true)]
    [InlineData(3, 1, 5, 75, false)]
    [InlineData(2, 1, 1, 66.6, true)]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(int.MaxValue, int.MaxValue, 1, 50, true)]
    public void ThresholdUsesTotalReportsAndFloatingPointPercentage(int yes, int no, int minimum, double percentage, bool expected)
    {
        var rule = Rule(new TopicCondition { TopicId = 1, MinTotalReports = minimum, MinYesPercentage = percentage });
        Assert.Equal(expected, RuleEvaluator.Evaluate(rule, Stats(new TopicStat(1, yes, no))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void UnknownUsesConfiguredPolicy(bool failClosed, bool expected)
    {
        var rule = Rule(new TopicCondition { TopicId = 1 });
        rule.FailClosed = failClosed;
        Assert.Equal(expected, RuleEvaluator.Evaluate(rule, null));
        Assert.Equal(expected, RuleEvaluator.Evaluate(rule, Stats()));
        Assert.Equal(expected, RuleEvaluator.Evaluate(rule, Stats(new TopicStat(1, 0, 0))));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void PerTopicOperatorsUseAndBeforeOrWithoutChangingConditionOrder(bool a, bool b, bool c)
    {
        var first = new TopicCondition { TopicId = 1, OperatorBefore = LogicalOperator.Or };
        var second = new TopicCondition { TopicId = 2, OperatorBefore = LogicalOperator.Or };
        var third = new TopicCondition { TopicId = 3, OperatorBefore = LogicalOperator.And };
        var rule = Rule(first, second, third);
        var stats = Stats(new TopicStat(1, a ? 1 : 0, a ? 0 : 1), new TopicStat(2, b ? 1 : 0, b ? 0 : 1), new TopicStat(3, c ? 1 : 0, c ? 0 : 1));
        Assert.Equal(a || (b && c), RuleEvaluator.Evaluate(rule, stats));
        second.OperatorBefore = LogicalOperator.And;
        third.OperatorBefore = LogicalOperator.Or;
        Assert.Equal((a && b) || c, RuleEvaluator.Evaluate(rule, stats));
        Assert.Equal(new[] { 1, 2, 3 }, rule.Groups[0].Conditions.Select(condition => condition.TopicId));
    }

    [Fact]
    public void MixedOperatorsPreserveUnknownPolicyAndLegacyGroupFallback()
    {
        var rule = Rule(new TopicCondition { TopicId = 1 },
            new TopicCondition { TopicId = 2, OperatorBefore = LogicalOperator.Or },
            new TopicCondition { TopicId = 3 });
        var stats = Stats(new TopicStat(1, 1, 0), new TopicStat(3, 0, 1));
        Assert.True(RuleEvaluator.Evaluate(rule, stats)); // true OR (unknown AND false)
        stats = Stats(new TopicStat(1, 0, 1), new TopicStat(3, 1, 0));
        Assert.False(RuleEvaluator.Evaluate(rule, stats));
        rule.FailClosed = true;
        Assert.True(RuleEvaluator.Evaluate(rule, stats));
        rule.Groups[0].Operator = LogicalOperator.Or;
        rule.FailClosed = false;
        Assert.True(RuleEvaluator.Evaluate(rule, stats)); // null operator falls back to OR
    }

    [Fact]
    public void GroupsAndRootUseIndependentOperators()
    {
        var rule = Rule(new TopicCondition { TopicId = 1 }, new TopicCondition { TopicId = 2 });
        var stats = Stats(new TopicStat(1, 1, 0), new TopicStat(2, 0, 1), new TopicStat(3, 1, 0));
        Assert.False(RuleEvaluator.Evaluate(rule, stats));
        rule.Groups[0].Operator = LogicalOperator.Or;
        Assert.True(RuleEvaluator.Evaluate(rule, stats));
        rule.Groups.Add(new ConditionGroup { Conditions = [new TopicCondition { TopicId = 2 }] });
        Assert.False(RuleEvaluator.Evaluate(rule, stats));
        rule.RootOperator = LogicalOperator.Or;
        Assert.True(RuleEvaluator.Evaluate(rule, stats));
    }

    [Fact]
    public void KnownResultsCanResolveUnknownConditions()
    {
        var rule = Rule(new TopicCondition { TopicId = 1 }, new TopicCondition { TopicId = 2 });
        rule.FailClosed = true;
        Assert.False(RuleEvaluator.Evaluate(rule, Stats(new TopicStat(1, 0, 1))));
        rule.FailClosed = false;
        rule.Groups[0].Operator = LogicalOperator.Or;
        Assert.True(RuleEvaluator.Evaluate(rule, Stats(new TopicStat(1, 1, 0))));
    }

    [Fact]
    public void EmptyAndDisabledRulesDoNotBlock()
    {
        Assert.False(RuleEvaluator.Evaluate(new TriggerRule { FailClosed = true }, null));
        var rule = Rule(new TopicCondition { TopicId = 1 });
        rule.Enabled = false;
        rule.FailClosed = true;
        Assert.False(RuleEvaluator.Evaluate(rule, null));
        rule.Enabled = true;
        rule.Groups[0].Conditions.Clear();
        Assert.False(RuleEvaluator.Evaluate(rule, null));
    }

    [Fact]
    public void UserSelectionSupportsExplicitUsersNewUsersAndRegex()
    {
        var user = Guid.NewGuid();
        var rule = new TriggerRule();
        Assert.False(RuleEvaluator.IsUserTargeted(rule, user, "Alice"));
        rule.TargetUserIds.Add(user);
        Assert.True(RuleEvaluator.IsUserTargeted(rule, user, "Alice"));
        rule.TargetUserIds.Clear();
        rule.ApplyToNewUsersByDefault = true;
        Assert.True(RuleEvaluator.IsUserTargeted(rule, user, "Alice", true));
        Assert.False(RuleEvaluator.IsUserTargeted(rule, user, "Alice", false));
        rule.UsernameRegex = "^Alice$";
        Assert.True(RuleEvaluator.IsUserTargeted(rule, user, "Alice"));
        Assert.False(RuleEvaluator.IsUserTargeted(rule, user, "Malice"));
        rule.UsernameRegex = "[";
        Assert.False(RuleEvaluator.IsUserTargeted(rule, user, "Alice"));
        rule.ApplyToAllUsers = true;
        Assert.True(RuleEvaluator.IsUserTargeted(rule, user, "Alice"));
    }

    [Fact]
    public void PathologicalRegexIsBounded()
    {
        var rule = new TriggerRule { UsernameRegex = "^(a+)+$" };
        Assert.False(RuleEvaluator.IsUserTargeted(rule, Guid.NewGuid(), new string('a', 100_000) + "!"));
    }

    private static TriggerRule Rule(params TopicCondition[] conditions)
        => new() { Groups = [new ConditionGroup { Conditions = [.. conditions] }] };

    private static IReadOnlyDictionary<int, TopicStat> Stats(params TopicStat[] stats)
        => stats.ToDictionary(stat => stat.TopicId);
}
