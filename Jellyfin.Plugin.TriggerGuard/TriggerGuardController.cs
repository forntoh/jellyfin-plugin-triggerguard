using System.Text.RegularExpressions;
using MediaBrowser.Controller.Library;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.TriggerGuard;

[ApiController]
[Route("TriggerGuard")]
[Authorize(Policy = Policies.RequiresElevation)]
public sealed class TriggerGuardController(IUserManager userManager, DtddProvider provider, PolicySyncService sync) : ControllerBase
{
    [HttpGet("Enhanced/Status")]
    public ActionResult<EnhancedIntegrationStatus> EnhancedStatus() => Ok(provider.GetEnhancedStatus());

    [HttpPost("Enhanced/Import")]
    public async Task<ActionResult<EnhancedImportSummary>> ImportEnhanced(CancellationToken cancellationToken)
        => Ok(await sync.ImportEnhancedOnlyAsync(cancellationToken).ConfigureAwait(false));

    [HttpPost("Apply")]
    public async Task<IActionResult> Apply(CancellationToken cancellationToken)
    {
        await sync.ApplyAsync(new Progress<double>(), cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Items")]
    public ActionResult<TriggerGuardItemPage> Items([FromQuery] string? searchTerm,
        [FromQuery] int startIndex = 0, [FromQuery] int limit = 25, [FromQuery] string status = "all")
    {
        if (startIndex < 0 || limit < 1 || limit > 100) return BadRequest(new { Error = "Use a nonnegative start index and a limit between 1 and 100." });
        if (status is not ("all" or "tagged" or "ignored")) return BadRequest(new { Error = "Status must be all, tagged, or ignored." });
        return Ok(sync.GetManagedItems(searchTerm, startIndex, limit, status));
    }

    [HttpPost("Items/{itemId:guid}/Exclude")]
    public async Task<IActionResult> Exclude(Guid itemId, CancellationToken cancellationToken)
        => await sync.SetExcludedAsync(itemId, true, cancellationToken).ConfigureAwait(false) ? NoContent() : NotFound();

    [HttpDelete("Items/{itemId:guid}/Exclude")]
    public async Task<IActionResult> Restore(Guid itemId, CancellationToken cancellationToken)
        => await sync.SetExcludedAsync(itemId, false, cancellationToken).ConfigureAwait(false) ? NoContent() : NotFound();

    [AllowAnonymous]
    [HttpGet("Branding/Logo")]
    public IActionResult Logo()
    {
        var stream = typeof(Plugin).Assembly.GetManifestResourceStream("Jellyfin.Plugin.TriggerGuard.Branding.doesthedogdie.svg");
        return stream is null ? NotFound() : File(stream, "image/svg+xml");
    }

    [HttpGet("Topics")]
    public async Task<ActionResult<IReadOnlyList<DtddTopic>>> Topics([FromQuery] string? query, CancellationToken cancellationToken)
    {
        try { return Ok(await provider.Current.SearchTopicsAsync(query ?? string.Empty, cancellationToken)); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or TaskCanceledException)
        { return StatusCode(503, new { Error = "DTDD topic search is unavailable." }); }
    }

    [HttpGet("Topics/Status")]
    public ActionResult<TopicCatalogueStatus> TopicsStatus() => Ok(provider.Current.GetTopicCatalogueStatus());

    [HttpPost("Topics/Refresh")]
    public async Task<ActionResult<TopicCatalogueStatus>> RefreshTopics([FromQuery] bool refresh = true, CancellationToken cancellationToken = default)
    {
        var result = await provider.Current.RefreshTopicsAsync(refresh, cancellationToken).ConfigureAwait(false);
        return result.Available ? Ok(result) : StatusCode(503, result);
    }

    [HttpDelete("Topics/Cache")]
    public async Task<IActionResult> ClearTopics(CancellationToken cancellationToken)
    {
        await provider.Current.ClearTopicsAsync(cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Cache/Items")]
    public ActionResult<TriggerGuardCachePage> CachedItems([FromQuery] string? searchTerm,
        [FromQuery] int startIndex = 0, [FromQuery] int limit = 25, [FromQuery] string status = "all")
    {
        if (startIndex < 0 || limit < 1 || limit > 100) return BadRequest(new { Error = "Use a nonnegative start index and a limit between 1 and 100." });
        if (status is not ("all" or "fresh" or "stale")) return BadRequest(new { Error = "Status must be all, fresh, or stale." });
        return Ok(sync.GetCachedTitles(searchTerm, startIndex, limit, status));
    }

    [HttpGet("Cache/Items/{imdbId}")]
    public ActionResult<TriggerGuardCachedTitleDetails> CachedItem(string imdbId)
    {
        var result = sync.GetCachedTitle(imdbId);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("Cache/Refresh")]
    public async Task<ActionResult<DtddLookupResult>> Refresh([FromQuery] string imdbId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imdbId)) return BadRequest(new { Error = "IMDb ID is required." });
        var result = await provider.Current.LookupAsync(imdbId, refresh: true, cancellationToken);
        return result.IsAvailable ? Ok(result) : StatusCode(503, result);
    }

    [HttpPost("Cache/Clear")]
    public async Task<IActionResult> Clear(CancellationToken cancellationToken, [FromQuery] string? imdbId = null)
    {
        if (imdbId is not null)
        {
            if (string.IsNullOrWhiteSpace(imdbId)) return BadRequest(new { Error = "IMDb ID is required." });
            await provider.Current.ClearCacheEntryAsync(imdbId, cancellationToken);
        }
        else await provider.Current.ClearCacheAsync(cancellationToken);
        return NoContent();
    }

    [HttpGet("Users")]
    public ActionResult<IReadOnlyList<TriggerGuardUser>> Users() => Ok(GetUsers());

    [HttpGet("Preview")]
    public ActionResult<IReadOnlyList<TriggerGuardUser>> Preview([FromQuery] string? pattern)
    {
        try { return Ok(MatchUsers(GetUsers(), pattern)); }
        catch (ArgumentException) { return BadRequest(new { Error = "Invalid username regular expression." }); }
        catch (RegexMatchTimeoutException) { return BadRequest(new { Error = "Username regular expression exceeded its time limit." }); }
    }

    [NonAction]
    public static IReadOnlyList<TriggerGuardUser> MatchUsers(IEnumerable<TriggerGuardUser> users, string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return Array.Empty<TriggerGuardUser>();
        var regex = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        return users.Where(user => regex.IsMatch(user.Name)).ToArray();
    }

    private TriggerGuardUser[] GetUsers() => userManager.GetUsers()
        .Select(user => new TriggerGuardUser(user.Id, user.Username)).ToArray();
}

public sealed record TriggerGuardUser(Guid Id, string Name);
