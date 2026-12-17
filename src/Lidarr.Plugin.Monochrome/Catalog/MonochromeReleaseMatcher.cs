using System.Text.RegularExpressions;

namespace Lidarr.Plugin.Monochrome;

internal enum Status { None, Conflict, Possible, Ambiguous, Exact, TrackMatch }
internal record Evidence(string Id, Status Status, string Reason);
internal record MatchResult(Status Status, IReadOnlyList<Evidence> Reasons);

internal sealed class MonochromeReleaseMatcher
{
    internal static string Normalize(string? text) =>
        Regex.Replace((text ?? "").Normalize().Trim(), @"\s+", " ").ToUpperInvariant();

    private static string? Barcode(string? text)
    {
        if (text is not { Length: 8 or 12 or 13 or 14 } || !text.All(char.IsAsciiDigit) || text.All(c => c == '0')) return null;
        var sum = text.Reverse().Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
        return sum % 10 == 0 ? text.PadLeft(14, '0') : null;
    }

    public MatchResult Match(Detail wanted, IReadOnlyList<Detail> candidates)
    {
        var evidence = candidates.Select(c => Compare(wanted, c)).ToArray();
        var viable = evidence.Where(e => e.Status != Status.Conflict).ToArray();
        return new(viable.Length switch
        {
            0 => evidence.Length == 0 ? Status.None : Status.Conflict,
            1 => viable[0].Status,
            _ => Status.Ambiguous
        }, evidence);
    }

    private static bool Complete(Detail album, Song[] songs)
    {
        if (songs.Length == 0 || album.TrackCount != songs.Length || album.DiscCount is not > 0) return false;
        int disc = 0, position = 0;
        foreach (var song in songs)
        {
            if (song.DiscNumber == disc + 1) { disc++; position = 0; }
            if (disc == 0 || song.DiscNumber != disc || song.TrackNumber != ++position) return false;
        }
        return disc == album.DiscCount;
    }

    private static Evidence Compare(Detail a, Detail b)
    {
        Evidence Result(Status status, string reason) => new(b.Id, status,
            a.Year != null && b.Year != null && a.Year != b.Year ? reason + " (Jahr abweichend)" : reason);
        if (string.IsNullOrWhiteSpace(a.Artists.FirstOrDefault()) || string.IsNullOrWhiteSpace(b.Artists.FirstOrDefault()) ||
            string.IsNullOrWhiteSpace(a.Title) || string.IsNullOrWhiteSpace(b.Title))
            return Result(Status.Possible, "Grunddaten fehlen");
        if (Normalize(a.Artists[0]) != Normalize(b.Artists[0]) || Normalize(a.Title) != Normalize(b.Title))
            return Result(Status.Conflict, "Künstler oder Titel");
        if (Normalize(a.Edition) != Normalize(b.Edition) || (a.Explicit.HasValue && b.Explicit.HasValue && a.Explicit != b.Explicit) ||
            (a.ReleaseType != null && b.ReleaseType != null && Normalize(a.ReleaseType) != Normalize(b.ReleaseType)))
            return Result(Status.Conflict, "Ausgabe");
        var left = Barcode(a.Gtin);
        var right = Barcode(b.Gtin);
        if ((a.ReleaseMbid != null && b.ReleaseMbid != null && a.ReleaseMbid != b.ReleaseMbid) ||
            (a.GroupMbid != null && b.GroupMbid != null && a.GroupMbid != b.GroupMbid) ||
            (left != null && right != null && left != right))
            return Result(Status.Conflict, "Release-ID");
        var x = a.Tracks ?? [];
        var y = b.Tracks ?? [];
        if (!Complete(a, x) || !Complete(b, y)) return Result(Status.Possible, "Trackliste unvollständig");
        if (x.Length != y.Length) return Result(Status.Conflict, "Trackzahl");
        var recordings = true;
        foreach (var (first, second) in x.Zip(y))
        {
            if (first.DiscNumber != second.DiscNumber || first.TrackNumber != second.TrackNumber)
                return Result(Status.Conflict, "Discstruktur");
            var code = Normalize(first.Isrc);
            var other = Normalize(second.Isrc);
            if (code != "" && other != "" && code != other) return Result(Status.Conflict, "ISRC");
            recordings &= code == other && Regex.IsMatch(code, "^[A-Z]{2}[A-Z0-9]{3}[0-9]{7}$");
        }
        // Lidarr does not supply recording identifiers or an explicit flag.
        static string TrackTitle(string? title) => Regex.Replace(Normalize(title), @"\s*-\s*", "-");
        if (a.Year is > 0 && a.Year == b.Year && !string.IsNullOrWhiteSpace(a.ReleaseType) &&
            !string.IsNullOrWhiteSpace(b.ReleaseType) && x.Zip(y).All(pair =>
                !string.IsNullOrWhiteSpace(pair.First.Title) &&
                TrackTitle(pair.First.Title) == TrackTitle(pair.Second.Title) &&
                pair.First.Duration is > 0 && pair.Second.Duration is > 0 &&
                Math.Abs(pair.First.Duration.Value - pair.Second.Duration.Value) <= 2000))
            return Result(Status.TrackMatch, "Tracktitel und Laufzeiten");
        if (a.Explicit != b.Explicit || (a.ReleaseType == null) != (b.ReleaseType == null))
            return Result(Status.Possible, "Ausgabe unklar");
        if (a.ReleaseMbid is Guid id && id != Guid.Empty && id == b.ReleaseMbid) return Result(Status.Exact, "Release-MBID");
        if (left != null && left == right) return Result(Status.Exact, "GTIN");
        return recordings ? Result(Status.Exact, "ISRC-Liste") : Result(Status.Possible, "Identifikatoren fehlen");
    }
}
