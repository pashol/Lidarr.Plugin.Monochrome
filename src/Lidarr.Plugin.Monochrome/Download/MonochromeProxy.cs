using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients;

namespace Lidarr.Plugin.Monochrome;

public interface IMonochromeProxy
{
    SidecarJob CreateJob(MonochromeClientSettings settings, string releaseId, string quality);
    List<SidecarJob> GetJobs(MonochromeClientSettings settings);
    void RemoveJob(MonochromeClientSettings settings, string id);
    SidecarSettingsResponse GetSettings(MonochromeClientSettings settings);
}

public sealed class MonochromeProxy : IMonochromeProxy
{
    private static readonly HttpClient Transport = MonochromeCatalogClient.CreateTransport();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    private readonly HttpClient http;

    public MonochromeProxy() => http = Transport;

    internal MonochromeProxy(HttpClient http) => this.http = http;

    public SidecarJob CreateJob(MonochromeClientSettings settings, string releaseId, string quality)
    {
        var payload = JsonSerializer.Serialize(new CreateJobRequest { ReleaseId = releaseId, Quality = quality }, JsonOptions);
        return Send<SidecarJob>(settings, HttpMethod.Post, "/api/jobs", payload);
    }

    public List<SidecarJob> GetJobs(MonochromeClientSettings settings) =>
        Send<SidecarJobsResponse>(settings, HttpMethod.Get, "/api/jobs", null).Jobs ?? [];

    public void RemoveJob(MonochromeClientSettings settings, string id) =>
        Send<object>(settings, HttpMethod.Delete, $"/api/jobs/{Uri.EscapeDataString(id)}", null);

    public SidecarSettingsResponse GetSettings(MonochromeClientSettings settings) =>
        Send<SidecarSettingsResponse>(settings, HttpMethod.Get, "/api/settings", null);

    private T Send<T>(MonochromeClientSettings settings, HttpMethod method, string path, string? json)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(settings.BaseUri()), path));
        if (!string.IsNullOrWhiteSpace(settings.Token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token.Trim());
        if (json != null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = http.SendAsync(request).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new DownloadClientException("Failed to connect to Monochrome sidecar, check your settings.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new DownloadClientException("Monochrome sidecar request failed: {0}", (int)response.StatusCode);

            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (typeof(T) == typeof(object)) return default;
            return JsonSerializer.Deserialize<T>(body, JsonOptions)
                ?? throw new DownloadClientException("Monochrome sidecar returned an invalid response.");
        }
    }

    internal static (string ReleaseId, string Quality) ParseReleaseUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            throw new DownloadClientException("Invalid Monochrome release URL: {0}", url);

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var index = Array.LastIndexOf(segments, "releases");
        if (index < 0 || index + 1 >= segments.Length)
            throw new DownloadClientException("Monochrome release URL does not contain a release id: {0}", url);

        var quality = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && p[0] == "quality")
            .Select(p => Uri.UnescapeDataString(p[1]))
            .FirstOrDefault() ?? "lossless";
        if (quality is not ("lossless" or "high" or "low"))
            throw new DownloadClientException("Unsupported Monochrome quality: {0}", quality);

        return (Uri.UnescapeDataString(segments[index + 1]), quality);
    }

    internal static DownloadClientItem ToDownloadClientItem(SidecarJob job)
    {
        var status = job.Status switch
        {
            "downloading" => DownloadItemStatus.Downloading,
            "completed" => DownloadItemStatus.Completed,
            "failed" => DownloadItemStatus.Failed,
            _ => DownloadItemStatus.Queued
        };

        var item = new DownloadClientItem
        {
            DownloadId = job.Id,
            Title = string.IsNullOrWhiteSpace(job.Artist) ? job.Title : $"{job.Artist} - {job.Title}",
            TotalSize = job.TotalSize,
            RemainingSize = job.TotalSize > 0 ? job.TotalSize * (100 - job.Progress) / 100 : job.RemainingSize,
            Status = status,
            CanMoveFiles = status == DownloadItemStatus.Completed,
            CanBeRemoved = true,
            Message = job.Error
        };

        // A failed (incomplete) job must never look importable to Lidarr.
        if (status == DownloadItemStatus.Completed && !string.IsNullOrWhiteSpace(job.OutputPath))
            item.OutputPath = new OsPath(job.OutputPath);

        return item;
    }
}
