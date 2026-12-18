using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.TriggerGuard;

/// <summary>Evaluates whether a rule requests blocking. No network or playback dependencies.</summary>
public static class RuleEvaluator
{
    public static bool Evaluate(TriggerRule rule, IReadOnlyDictionary<int, TopicStat>? stats)
    {
        if (!rule.Enabled || rule.Groups.Count == 0)
            return false;

        return Combine(rule.RootOperator, rule.Groups.Select(group =>
            EvaluateGroup(group, stats)), rule.FailClosed);
    }

    private static bool? EvaluateGroup(ConditionGroup group, IReadOnlyDictionary<int, TopicStat>? stats)
    {
        if (group.Conditions.Count == 0) return false;
        // AND binds more tightly than OR. Null operators retain the legacy group operator.
        var terms = new List<bool?>();
        bool? term = EvaluateCondition(group.Conditions[0], stats);
        foreach (var condition in group.Conditions.Skip(1))
        {
            var value = EvaluateCondition(condition, stats);
            if ((condition.OperatorBefore ?? group.Operator) == LogicalOperator.And)
                term = Combine(LogicalOperator.And, [term, value]);
            else { terms.Add(term); term = value; }
        }
        terms.Add(term);
        return Combine(LogicalOperator.Or, terms);
    }

    public static bool IsUserTargeted(TriggerRule rule, Guid userId, string username, bool isNewUser = false)
    {
        if (rule.ApplyToAllUsers || rule.TargetUserIds.Contains(userId) ||
            (isNewUser && rule.ApplyToNewUsersByDefault))
            return true;

        if (string.IsNullOrWhiteSpace(rule.UsernameRegex))
            return false;

        try
        {
            return Regex.IsMatch(username, rule.UsernameRegex, RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException) { return false; }
        catch (RegexMatchTimeoutException) { return false; }
    }

    private static bool? EvaluateCondition(TopicCondition condition, IReadOnlyDictionary<int, TopicStat>? stats)
    {
        if (stats is null || !stats.TryGetValue(condition.TopicId, out var stat) || stat.YesSum < 0 || stat.NoSum < 0)
            return null;

        long total = (long)stat.YesSum + stat.NoSum;
        if (total == 0) return null;
        return total >= condition.MinTotalReports &&
            (double)stat.YesSum / total * 100 >= condition.MinYesPercentage;
    }

    // Three-valued logic preserves decisive known results before applying the unknown policy.
    private static bool? Combine(LogicalOperator op, IEnumerable<bool?> values)
    {
        bool unknown = false;
        foreach (var value in values)
        {
            if (value is null) unknown = true;
            else if (op == LogicalOperator.And && !value.Value) return false;
            else if (op == LogicalOperator.Or && value.Value) return true;
        }

        return unknown ? null : op == LogicalOperator.And;
    }

    private static bool Combine(LogicalOperator op, IEnumerable<bool?> values, bool failClosed)
        => Combine(op, values) ?? failClosed;
}
