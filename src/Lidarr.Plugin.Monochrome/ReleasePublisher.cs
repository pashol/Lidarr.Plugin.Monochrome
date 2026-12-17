using System.Text.RegularExpressions;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Music;
using NzbDrone.Core.Parser.Model;

namespace Lidarr.Plugin.Monochrome;

internal static class ReleasePublisher
{
    public static Detail WantedFromAlbum(AlbumSearchCriteria criteria, Album? albumOverride = null, ITrackService? trackService = null)
    {
        var album = albumOverride ?? criteria.Albums?.FirstOrDefault();
        var tracks = criteria.Tracks ?? [];
        if (albumOverride != null)
            tracks = tracks.Where(t => t.Album?.Id == albumOverride.Id).ToList();
        if (tracks.Count == 0 && album is { Id: > 0 } && trackService != null)
            tracks = trackService.GetTracksByAlbum(album.Id);

        var songs = tracks
            .OrderBy(t => t.MediumNumber <= 0 ? 1 : t.MediumNumber)
            .ThenBy(t => t.AbsoluteTrackNumber)
            .Select((t, i) => new Song(
                t.MediumNumber <= 0 ? 1 : t.MediumNumber,
                ParseTrackNumber(t.TrackNumber, t.AbsoluteTrackNumber > 0 ? t.AbsoluteTrackNumber : i + 1),
                null, t.Title, t.Duration))
            .ToArray();

        return new Detail(
            album?.ForeignAlbumId ?? "",
            albumOverride?.Title ?? criteria.AlbumTitle,
            [criteria.Artist?.Name ?? ""],
            Edition: album?.Disambiguation ?? criteria.Disambiguation,
            Year: albumOverride?.ReleaseDate?.Year ?? (criteria.AlbumYear > 0 ? criteria.AlbumYear : null),
            ReleaseType: album?.AlbumType,
            DiscCount: songs.Length == 0 ? null : songs.Max(s => s.DiscNumber),
            TrackCount: songs.Length == 0 ? null : songs.Length,
            Tracks: songs.Length == 0 ? null : songs);
    }

    private static int ParseTrackNumber(string? value, int fallback)
    {
        var match = Regex.Match(value ?? "", @"^\s*(\d+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out var number) && number > 0 ? number : fallback;
    }

    public static IReadOnlyList<Detail> Publishable(SearchResult result, bool interactive)
    {
        if (!interactive && (!result.Complete || result.Match.Status is not (Status.Exact or Status.TrackMatch)))
            return [];
        var allowed = interactive ? new[] { Status.Exact, Status.TrackMatch, Status.Possible } : [Status.Exact, Status.TrackMatch];
        var byId = result.Candidates.ToDictionary(c => c.Id);
        return result.Match.Reasons
            .Where(e => allowed.Contains(e.Status) && byId.ContainsKey(e.Id))
            .Select(e => byId[e.Id])
            .ToList();
    }

    public static ReleaseInfo ToReleaseInfo(Detail candidate, string quality, Uri catalogBase)
    {
        var (codec, container, suffix) = quality switch
        {
            "lossless" => ("FLAC", "Lossless", " [FLAC] [WEB]"),
            "high" => ("MP3", "320", " [MP3 320] [WEB]"),
            _ => (null, null, " [WEB]")
        };

        var artist = candidate.Artists.FirstOrDefault() ?? "";
        var title = $"{artist} - {candidate.Title}";
        if (candidate.Year is > 0) title += $" ({candidate.Year})";
        if (candidate.Explicit == true) title += " [Explicit]";
        title += suffix;

        var downloadUrl = new Uri(catalogBase, $"releases/{Uri.EscapeDataString(candidate.Id)}?quality={Uri.EscapeDataString(quality)}");

        return new ReleaseInfo
        {
            Guid = $"monochrome-{candidate.Id}-{quality}",
            Title = title,
            Artist = artist,
            Album = candidate.Title,
            DownloadUrl = downloadUrl.AbsoluteUri,
            InfoUrl = new Uri(catalogBase, $"releases/{Uri.EscapeDataString(candidate.Id)}").AbsoluteUri,
            PublishDate = candidate.Year is > 0
                ? new DateTime(candidate.Year.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                : DateTime.UtcNow,
            Size = 0,
            Codec = codec,
            Container = container,
            DownloadProtocol = nameof(MonochromeDownloadProtocol)
        };
    }
}
