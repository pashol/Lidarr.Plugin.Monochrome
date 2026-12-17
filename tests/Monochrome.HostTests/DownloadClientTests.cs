using System.Net;
using System.Text;
using NzbDrone.Core.Download;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.ThingiProvider;

namespace Lidarr.Plugin.Monochrome;

public class DownloadClientTests
{
    private static MonochromeClientSettings Settings() => new()
    {
        Host = "monochrome-sidecar",
        Port = 7331,
        Token = "tok123"
    };

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public List<(string Url, string? Auth, string Body)> Requests { get; } = [];
        private readonly string _response;

        public CaptureHandler(string response) => _response = response;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(token);
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_response, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class StubProxy : IMonochromeProxy
    {
        public string? ReleaseId { get; private set; }
        public string? Quality { get; private set; }

        public SidecarJob CreateJob(MonochromeClientSettings settings, string releaseId, string quality)
        {
            ReleaseId = releaseId;
            Quality = quality;
            return new SidecarJob { Id = "job9", ReleaseId = releaseId, Quality = quality, Status = "queued" };
        }

        public List<SidecarJob> GetJobs(MonochromeClientSettings settings) =>
            [new SidecarJob
            {
                Id = "job9", Status = "completed", Progress = 100, TotalSize = 1000,
                Title = "Misbehaviour", Artist = "Fred V", OutputPath = "/downloads/monochrome/Fred V - Misbehaviour"
            }];

        public void RemoveJob(MonochromeClientSettings settings, string id) { }
        public SidecarSettingsResponse GetSettings(MonochromeClientSettings settings) =>
            new() { DownloadLocation = "/downloads/monochrome" };
    }

    private sealed class TestDefinition : ProviderDefinition { }

    private static MonochromeDownloadClient Client(IMonochromeProxy proxy) => new(
        proxy, null!, null!, null!, null!, NLog.LogManager.GetCurrentClassLogger())
    {
        Definition = new TestDefinition { Settings = Settings() }
    };

    [Test]
    public void ProxyCreateJobPostsReleaseQualityAndToken()
    {
        var handler = new CaptureHandler("""{"id":"job1","releaseId":"r1","quality":"lossless","status":"queued"}""");
        using var http = new HttpClient(handler);
        var proxy = new MonochromeProxy(http);

        var job = proxy.CreateJob(Settings(), "r1", "lossless");

        Assert.That(job.Id, Is.EqualTo("job1"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
        Assert.That(handler.Requests[0].Url, Does.Contain("/api/jobs"));
        Assert.That(handler.Requests[0].Auth, Is.EqualTo("Bearer tok123"));
        Assert.That(handler.Requests[0].Body, Does.Contain("\"releaseId\":\"r1\"").And.Contain("\"quality\":\"lossless\""));
    }

    [Test]
    public void ParseReleaseUrlExtractsIdAndQuality()
    {
        var (id, quality) = MonochromeProxy.ParseReleaseUrl(
            "https://conductor.monochrome.st/catalog/releases/abc%3A123?quality=high");
        Assert.That(id, Is.EqualTo("abc:123"));
        Assert.That(quality, Is.EqualTo("high"));
        Assert.Throws<NzbDrone.Core.Download.Clients.DownloadClientException>(
            () => MonochromeProxy.ParseReleaseUrl("https://example.org/other"));
    }

    [Test]
    public void MapperMapsCompletedJobAndDropsOutputPathOnFailure()
    {
        var done = MonochromeProxy.ToDownloadClientItem(new SidecarJob
        {
            Id = "j1", Status = "completed", Progress = 100, TotalSize = 1000,
            Title = "Misbehaviour", Artist = "Fred V", OutputPath = "/downloads/monochrome/A - B"
        });
        Assert.That(done.Status, Is.EqualTo(DownloadItemStatus.Completed));
        Assert.That(done.OutputPath, Is.Not.Null);
        Assert.That(done.RemainingSize, Is.EqualTo(0));

        var failed = MonochromeProxy.ToDownloadClientItem(new SidecarJob
        {
            Id = "j2", Status = "failed", Progress = 50, TotalSize = 1000,
            Title = "X", OutputPath = "/should/not/be/used", Error = "boom"
        });
        Assert.That(failed.Status, Is.EqualTo(DownloadItemStatus.Failed));
        Assert.That(failed.OutputPath.ToString(), Is.Null.Or.Empty);
    }

    [Test]
    public async Task ClientDownloadDelegatesParsedReleaseToProxy()
    {
        var proxy = new StubProxy();
        var client = Client(proxy);
        var remote = new RemoteAlbum
        {
            Release = new ReleaseInfo
            {
                DownloadUrl = "https://conductor.monochrome.st/catalog/releases/r1?quality=lossless"
            }
        };

        var id = await client.Download(remote, null!);

        Assert.That(id, Is.EqualTo("job9"));
        Assert.That(proxy.ReleaseId, Is.EqualTo("r1"));
        Assert.That(proxy.Quality, Is.EqualTo("lossless"));
        Assert.That(client.Protocol, Is.EqualTo(nameof(MonochromeDownloadProtocol)));
    }

    [Test]
    public void ClientGetItemsReturnsSidecarJobs()
    {
        var client = Client(new StubProxy());
        var items = client.GetItems().ToList();
        Assert.That(items, Has.Count.EqualTo(1));
        Assert.That(items[0].Status, Is.EqualTo(DownloadItemStatus.Completed));
        Assert.That(items[0].DownloadId, Is.EqualTo("job9"));
    }

    [Test]
    public void PluginRegistersOneDownloadClient()
    {
        var types = typeof(MonochromeIndexer).Assembly.GetExportedTypes();
        Assert.That(types.Count(typeof(NzbDrone.Core.Download.IDownloadClient).IsAssignableFrom), Is.EqualTo(1));
    }
}
