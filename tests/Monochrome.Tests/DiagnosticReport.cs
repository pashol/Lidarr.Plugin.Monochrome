namespace Lidarr.Plugin.Monochrome;

internal static class DiagnosticReport
{
    public static string Render(SearchResult result)
    {
        var lines = result.Candidates.Zip(result.Match.Reasons,(r,reason)=>
            $"{string.Join(", ",r.Artists)} – {r.Title} ({r.Year}) · {r.ReleaseType} · {r.DiscCount} Disc(s) · " +
            $"{r.Tracks?.Length ?? 0}/{r.TrackCount} Titel · {r.Id} · {reason.Reason}");
        return string.Join(Environment.NewLine,lines.Append($"Zuordnung: {result.Match.Status} · Vollständig: {result.Complete}")
            .Append("Audioqualität: unbekannt · Download: gesperrt"));
    }
}
