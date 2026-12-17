namespace Lidarr.Plugin.Monochrome;

internal record SearchResult(bool Complete, IReadOnlyList<Detail> Candidates, MatchResult Match);

internal sealed class CatalogSearch(MonochromeCatalogClient client, MonochromeReleaseMatcher matcher, TimeProvider clock)
{
    private const int Limit = 25;

    public async Task<SearchResult> FindAsync(Kind kind, Detail wanted, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var token = linked.Token;
        var candidates = new List<Detail>();
        var complete = true;
        try
        {
            var artist = wanted.Artists.First();
            var query = kind == Kind.Artist ? artist : $"{artist} {wanted.Title}";
            var hits = await client.SearchAsync(kind, query, Limit, token);
            if (kind == Kind.Release && hits.Count == 0)
                hits = await client.SearchAsync(Kind.Track, query, Limit, token);
            complete = hits.Count < Limit;
            IEnumerable<string> ids;
            if (kind == Kind.Artist)
            {
                var matches = hits.Where(h => MonochromeReleaseMatcher.Normalize(h.Title) == MonochromeReleaseMatcher.Normalize(artist))
                    .DistinctBy(h => h.Id).ToArray();
                if (matches.Length > 1) return new(false, [], new(Status.Ambiguous, []));
                if (matches.Length == 0) return new(complete, [], new(Status.None, []));
                var page = await client.GetAsync(Kind.Artist, matches[0].Id, token);
                if (page == null || MonochromeReleaseMatcher.Normalize(page.Title) != MonochromeReleaseMatcher.Normalize(artist))
                    return new(false, [], new(Status.None, []));
                ids = page.Releases ?? [];
            }
            else ids = hits.Select(h => h.ReleaseId!);

            foreach (var id in ids.Distinct(StringComparer.Ordinal))
            {
                var release = await client.GetAsync(Kind.Release, id, token);
                token.ThrowIfCancellationRequested();
                if (release == null) complete = false;
                else candidates.Add(release);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            complete = false;
        }
        catch (TimeoutException) when (candidates.Count > 0) { complete = false; }
        ct.ThrowIfCancellationRequested();
        var match = matcher.Match(wanted, candidates);
        if (!complete && match.Status == Status.Exact)
            match = new(Status.Possible, match.Reasons.Select(e => e.Status == Status.Exact
                ? e with { Status = Status.Possible, Reason = "Suche unvollständig" } : e).ToArray());
        return new(complete, candidates, match);
    }
}
