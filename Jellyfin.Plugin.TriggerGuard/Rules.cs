namespace Jellyfin.Plugin.TriggerGuard;

public enum LogicalOperator { And, Or }
public enum MediaScope { Episode, Series }

public sealed class TriggerRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public MediaScope MediaScope { get; set; } = MediaScope.Episode;
    public LogicalOperator RootOperator { get; set; } = LogicalOperator.And;
    public List<ConditionGroup> Groups { get; set; } = [];
    public bool FailClosed { get; set; }
    public bool ApplyToAllUsers { get; set; }
    public bool ApplyToNewUsersByDefault { get; set; }
    public List<Guid> TargetUserIds { get; set; } = [];
    public string UsernameRegex { get; set; } = string.Empty;
}

public sealed class ConditionGroup
{
    public LogicalOperator Operator { get; set; } = LogicalOperator.And;
    public List<TopicCondition> Conditions { get; set; } = [];
}

public sealed class TopicCondition
{
    public LogicalOperator? OperatorBefore { get; set; }
    public int TopicId { get; set; }
    public string TopicName { get; set; } = string.Empty;
    public int MinTotalReports { get; set; } = 1;
    public double MinYesPercentage { get; set; } = 50;
}
