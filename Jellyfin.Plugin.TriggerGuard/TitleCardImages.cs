using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.TriggerGuard;

public sealed record TitleCardImage(Guid ItemId, string ImageType, string ImageTag, int ImageIndex = 0);
public sealed record TitleCardImageSource(BaseItem Item, ImageType Type);

public static class TitleCardImages
{
    /// <summary>Prefer landscape artwork and episode stills; leave a placeholder rather than a portrait poster.</summary>
    public static TitleCardImageSource? Select(BaseItem item, BaseItem? series = null, Func<BaseItem, ImageType, bool>? hasImage = null)
    {
        hasImage ??= (source, type) => source.HasImage(type, 0);
        foreach (var type in new[] { ImageType.Thumb, ImageType.Backdrop })
            if (hasImage(item, type)) return new(item, type);
        if (item is Episode && hasImage(item, ImageType.Primary)) return new(item, ImageType.Primary);
        if (item is Episode && series is not null)
            foreach (var type in new[] { ImageType.Thumb, ImageType.Backdrop })
                if (hasImage(series, type)) return new(series, type);
        return null;
    }
}
