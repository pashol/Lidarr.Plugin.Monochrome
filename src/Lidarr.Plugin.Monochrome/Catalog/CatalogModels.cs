using System.Text.Json;

namespace Lidarr.Plugin.Monochrome;

internal enum Kind { Artist, Release, Track }
internal record Hit(string Id, string Title, string[] Artists, string? ReleaseId = null);
internal record Song(int DiscNumber, int TrackNumber, string? Isrc, string? Title = null, int? Duration = null);
internal record Detail(string Id, string Title, string[] Artists, string? ReleaseId = null,
    string? Edition = null, bool? Explicit = null, int? Year = null, string? Gtin = null,
    Guid? ReleaseMbid = null, Guid? GroupMbid = null, int? DiscCount = null, int? TrackCount = null,
    Song[]? Tracks = null, string[]? Releases = null, string? ReleaseType = null);

internal static class CatalogParser
{
    private static string? Text(this JsonElement row, string key) =>
        row.TryGetProperty(key, out var node) ? node.GetString() : null;
    private static string Required(string? value) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidDataException("Required catalog field missing.");
    private static int? Number(JsonElement row, string key) =>
        row.TryGetProperty(key, out var node) && node.ValueKind != JsonValueKind.Null ? node.GetInt32() : null;

    public static Hit ParseHit(JsonElement row, Kind kind)
    {
        var id = Required(row.Text(kind.ToString().ToLowerInvariant() + "Id") ?? row.Text("id"));
        if (kind == Kind.Artist)
            return new(id, Required(row.Text("displayName") ?? row.Text("name")), []);
        var names = row.TryGetProperty("artistNames", out var artists)
            ? artists.EnumerateArray().Select(a => Required(a.GetString())).ToArray()
            : row.GetProperty("artists").EnumerateArray().Select(a => Required(a.Text("name") ?? a.Text("displayName"))).ToArray();
        if (names.Length == 0) throw new InvalidDataException("Missing artist.");
        return new(id, Required(row.Text("title")), names, kind == Kind.Track ? Required(row.Text("releaseId")) : id);
    }

    public static Detail ParseDetail(JsonElement row, Kind kind, string expected)
    {
        var artist = kind == Kind.Artist && row.TryGetProperty("artist", out var nested) ? nested : row;
        var hit = ParseHit(artist, kind);
        if (hit.Id != expected) throw new InvalidDataException("Mismatched catalog ID.");
        if (kind == Kind.Artist)
        {
            var ids = new[] { "albums", "singles" }.SelectMany(k => row.GetProperty(k).EnumerateArray())
                .Select(r => Required(r.Text("releaseId") ?? r.Text("id"))).ToArray();
            return new(hit.Id, hit.Title, [], Releases: ids);
        }
        var songs = row.TryGetProperty("tracks", out var tracks)
            ? tracks.EnumerateArray().Select(t => new Song(Number(t, "discNumber") ?? 0,
                Number(t, "trackNumber") ?? 0, t.Text("isrc"), t.Text("title"), Number(t, "duration"))).ToArray() : null;
        return new(hit.Id, hit.Title, hit.Artists, hit.ReleaseId, row.Text("version"),
            row.TryGetProperty("explicit", out var flag) && flag.ValueKind != JsonValueKind.Null ? flag.GetBoolean() : null,
            DateTimeOffset.TryParse(row.Text("releaseDate"), out var date) ? date.Year : null,
            row.Text("upc") ?? row.Text("gtin"), DiscCount: Number(row, "discCount"), TrackCount: Number(row, "trackCount"),
            Tracks: songs, ReleaseType: row.Text("releaseType"));
    }
}
