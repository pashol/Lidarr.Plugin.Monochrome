using System.Net;
using System.Text.Json;

namespace Lidarr.Plugin.Monochrome;

internal sealed class MonochromeCatalogClient(HttpClient http, CatalogOptions options, TimeProvider clock)
{
    private readonly Uri root = options.Validate();
    private readonly SemaphoreSlim slots = new(2);
    private readonly Dictionary<Uri, (DateTimeOffset Expiry, object Data)> cache = new();

    public static HttpClient CreateTransport() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    private static string PathFor(Kind kind) => kind switch
    {
        Kind.Track => "tracks",
        Kind.Artist => "artists",
        Kind.Release => "releases",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public async Task<IReadOnlyList<Hit>> SearchAsync(Kind kind, string query, int limit, CancellationToken ct)
    {
        var path = PathFor(kind);
        var uri = new Uri(root, $"search/{path}?q={Uri.EscapeDataString(query)}&limit={limit}");
        return await Request<Hit[]>(uri, false, body =>
            body.GetProperty(path).EnumerateArray().Select(row => CatalogParser.ParseHit(row, kind)).ToArray(), ct)
            ?? throw new InvalidDataException();
    }

    public async Task<Detail?> GetAsync(Kind kind, string id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or "..") throw new ArgumentException("Invalid catalog ID.");
        var uri = new Uri(root, $"{PathFor(kind)}/{Uri.EscapeDataString(id)}");
        return await Request(uri, true, body => CatalogParser.ParseDetail(body, kind, id), ct);
    }

    private async Task<T?> Request<T>(Uri uri, bool detail, Func<JsonElement, T> parse, CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        lock (cache)
            if (cache.TryGetValue(uri, out var item) && item.Expiry > clock.GetUtcNow()) return (T)item.Data;

        for (var attempt = 0; ; attempt++)
        {
            var wait = TimeSpan.FromMilliseconds((500 << attempt) + Random.Shared.Next(251));
            await slots.WaitAsync(ct);
            try
            {
                using var timeout = new CancellationTokenSource(options.Timeout ?? TimeSpan.FromSeconds(15), clock);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, ct);
                using var response = await http.GetAsync(uri, linked.Token);
                if (detail && response.StatusCode == HttpStatusCode.NotFound) return null;
                if (response.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(linked.Token));
                    var value = parse(doc.RootElement);
                    lock (cache)
                    {
                        if (cache.Count >= 256) cache.Remove(cache.Keys.First());
                        cache[uri] = (clock.GetUtcNow().AddMinutes(5), value);
                    }
                    return value;
                }
                if (attempt >= options.Retries || ((int)response.StatusCode < 500 && (int)response.StatusCode != 429))
                    throw new HttpRequestException("Catalog request failed.", null, response.StatusCode);
                var retry = response.Headers.RetryAfter;
                var requested = retry?.Delta ?? (retry?.Date - clock.GetUtcNow());
                if (requested > wait) wait = requested.Value;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt >= options.Retries) throw new TimeoutException("Catalog timeout.");
            }
            catch (HttpRequestException e) when (e.StatusCode == null && attempt < options.Retries) { }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                throw new InvalidDataException("Unexpected catalog schema.");
            }
            finally { slots.Release(); }
            await Task.Delay(wait, clock, ct);
        }
    }
}
