using System.Net;
using System.Text;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Music;

namespace Lidarr.Plugin.Monochrome;

public class IndexerTests
{
    private sealed class CatalogHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = path.Contains("/search/releases")
                ? """{"releases":[{"releaseId":"r1","title":"Misbehaviour","artistNames":["Fred V"]}]}"""
                : path.Contains("/releases/r1")
                    ? """{"releaseId":"r1","title":"Misbehaviour","artistNames":["Fred V"],"releaseDate":"2026-11-27","upc":"5061002408183","discCount":1,"trackCount":1,"explicit":false,"releaseType":"SINGLE","tracks":[{"discNumber":1,"trackNumber":1,"isrc":"GBCJY2601082","title":"Misbehaviour","duration":181589}]}"""
                    : """{}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private static MonochromeIndexer Indexer()
    {
        return new MonochromeIndexer(new HttpClient(new CatalogHandler()))
        {
            Definition = new IndexerDefinition
            {
                Id = 42,
                Settings = new MonochromeSettings
                {
                    BaseUrl = "https://catalog.example/catalog",
                    Quality = "lossless"
                }
            }
        };
    }

    private static AlbumSearchCriteria AlbumCriteria(bool interactive) => new()
    {
        Artist = new Artist { Name = "Fred V" },
        AlbumTitle = "Misbehaviour",
        AlbumYear = 2026,
        InteractiveSearch = interactive,
        Albums = [new Album { Title = "Misbehaviour" }],
        Tracks = [new Track { MediumNumber = 1, TrackNumber = "1", AbsoluteTrackNumber = 1, Title = "Misbehaviour" }]
    };

    [Test]
    public async Task AutoOffersDistinctFlacAndMp3Releases()
    {
        var indexer = Indexer();
        var settings = (MonochromeSettings)indexer.Definition.Settings;
        settings.Quality = new MonochromeSettings().Quality;
        Assert.That(settings.Validate().IsValid, Is.True);
        var releases = await indexer.Fetch(AlbumCriteria(true));
        Assert.That(releases.Select(r => r.Guid), Is.EquivalentTo(new[] { "monochrome-r1-lossless", "monochrome-r1-high" }));
        Assert.That(releases.Single(r => r.Title.Contains("[MP3 320]")).DownloadUrl, Does.EndWith("?quality=high"));
        Assert.That(releases.Single(r => r.Title.Contains("[FLAC]")).DownloadUrl, Does.EndWith("?quality=lossless"));
    }

    [Test]
    public async Task InteractiveSearchPublishesPossibleMatch()
    {
        var releases = await Indexer().Fetch(AlbumCriteria(interactive: true));

        Assert.That(releases, Has.Count.EqualTo(1));
        var release = releases[0];
        Assert.That(release.Guid, Is.EqualTo("monochrome-r1-lossless"));
        Assert.That(release.DownloadUrl, Does.Contain("/catalog/releases/r1").And.Contain("quality=lossless"));
        Assert.That(release.DownloadProtocol, Is.EqualTo(nameof(MonochromeDownloadProtocol)));
        Assert.That(release.Title, Does.Contain("Misbehaviour").And.Contain("[FLAC]"));
        Assert.That(release.Codec, Is.EqualTo("FLAC"));
        Assert.That(release.IndexerId, Is.EqualTo(42));
    }

    [Test]
    public async Task InteractiveTitlePreservesLidarrCasing()
    {
        var criteria = AlbumCriteria(true);
        criteria.AlbumTitle = criteria.Albums[0].Title = "MISBEHAVIOUR";
        var release = (await Indexer().Fetch(criteria)).Single();
        Assert.That(release.Title, Does.Contain(" - MISBEHAVIOUR (2026)"));
    }

    [TestCase(181000, "Single", 1)]
    [TestCase(192000, "Single", 0)]
    [TestCase(181000, "EP", 0)]
    public async Task AutomaticSearchRequiresMatchingTrackAndEdition(int duration, string type, int count)
    {
        var criteria = AlbumCriteria(false);
        criteria.Albums[0].AlbumType = type;
        criteria.Tracks[0].Duration = duration;
        Assert.That(await Indexer().Fetch(criteria), Has.Count.EqualTo(count));
    }

    [Test]
    public async Task AutomaticSearchWithholdsPossibleMatch()
    {
        var releases = await Indexer().Fetch(AlbumCriteria(interactive: false));
        Assert.That(releases, Is.Empty);
    }

    [Test]
    public void RecentAndRssStayDisabled()
    {
        var indexer = Indexer();
        Assert.That(indexer.FetchRecent().Result, Is.Empty);
        Assert.That(indexer.SupportsRss, Is.False);
        Assert.That(indexer.SupportsSearch, Is.True);
        Assert.Throws<NotSupportedException>(() => indexer.GetDownloadRequest("https://example.org"));
    }

    [Test]
    public void PluginIsDiscoverable()
    {
        var types = typeof(MonochromeIndexer).Assembly.GetExportedTypes();
        Assert.That(types.Count(typeof(NzbDrone.Core.Plugins.IPlugin).IsAssignableFrom), Is.EqualTo(1));
        Assert.That(types.Count(typeof(IIndexer).IsAssignableFrom), Is.EqualTo(1));
        Assert.That(types.Count(typeof(NzbDrone.Core.Download.IDownloadClient).IsAssignableFrom), Is.EqualTo(1));
        Assert.That(new MonochromeSettings { BaseUrl = "http://example.org" }.Validate().IsValid, Is.False);
    }
}
