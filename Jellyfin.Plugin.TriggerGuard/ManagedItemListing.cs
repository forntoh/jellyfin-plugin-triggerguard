using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record TriggerGuardItem(Guid Id, string Name, string Type, string[] RuleNames,
    bool IsExcluded, bool IsTagged, string Context, Guid? PosterItemId = null, string? PrimaryImageTag = null,
    Guid? ImageItemId = null, string? ImageType = null, string? ImageTag = null, int ImageIndex = 0);
public sealed record TriggerGuardItemPage(IReadOnlyList<TriggerGuardItem> Items, int TotalRecordCount, int StartIndex);

public static class ManagedItemListing
{
    public static TriggerGuardItemPage Create(IReadOnlyList<BaseItem> items, IEnumerable<TriggerRule> rules,
        IReadOnlySet<Guid> excluded, IReadOnlyDictionary<Guid, HashSet<string>> planned,
        string? searchTerm, int startIndex, int limit, string status,
        Func<BaseItem, (Guid? ItemId, string? Tag)>? poster = null, Func<BaseItem, TitleCardImage?>? landscape = null)
    {
        var names = rules.GroupBy(rule => ManagedTags.ForRule(rule.Id), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Name, StringComparer.OrdinalIgnoreCase);
        var rows = items.Select(item =>
        {
            var actual = item.Tags.Where(ManagedTags.IsManaged).ToArray();
            var ignored = excluded.Contains(item.Id);
            var tags = ignored && planned.TryGetValue(item.Id, out var matches) ? matches.ToArray() : actual;
            var context = ItemContext.For(item);
            var image = poster?.Invoke(item) ?? (null, null);
            var card = landscape?.Invoke(item);
            return new TriggerGuardItem(item.Id, item.Name, item.GetType().Name,
                tags.Select(tag => names.TryGetValue(tag, out var name) && !string.IsNullOrWhiteSpace(name) ? name : tag)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), ignored, actual.Length > 0, context, image.Item1, image.Item2, card?.ItemId, card?.ImageType, card?.ImageTag, card?.ImageIndex ?? 0);
        }).Where(row => row.IsExcluded || row.IsTagged)
            .Where(row => status == "all" || (status == "ignored" ? row.IsExcluded : row.IsTagged))
            .Where(row => string.IsNullOrWhiteSpace(searchTerm) || row.Name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || row.Context.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                || row.RuleNames.Any(name => name.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Id).ToArray();
        return new(rows.Skip(startIndex).Take(limit).ToArray(), rows.Length, startIndex);
    }
}
