using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch.Definitions;

namespace Lidarr.Plugin.Monochrome;

public class IndexerTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task NoReleasesReachQueue(bool interactive)
    {
        using var http = new HttpClient(new DenyHandler());
        var indexer = new MonochromeIndexer(http);
        Assert.That(await indexer.Fetch(new AlbumSearchCriteria { InteractiveSearch = interactive }), Is.Empty);
        Assert.That(await indexer.Fetch(new ArtistSearchCriteria { InteractiveSearch = interactive }), Is.Empty);
        Assert.That(await indexer.FetchRecent(), Is.Empty);
        Assert.That(indexer.SupportsRss, Is.False);
        Assert.That(indexer.SupportsSearch, Is.False);
        Assert.Throws<NotSupportedException>(() => indexer.GetDownloadRequest("https://example.org"));
    }
    private class DenyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => throw new AssertionException("Unexpected HTTP request");
    }
    [Test]
    public void PluginIsDiscoverable()
    {
        var types = typeof(MonochromeIndexer).Assembly.GetExportedTypes();
        Assert.That(types.Count(typeof(NzbDrone.Core.Plugins.IPlugin).IsAssignableFrom), Is.EqualTo(1));
        Assert.That(types.Count(typeof(IIndexer).IsAssignableFrom), Is.EqualTo(1));
        Assert.That(types.Any(typeof(NzbDrone.Core.Download.IDownloadClient).IsAssignableFrom), Is.False);
        Assert.That(new MonochromeSettings { BaseUrl = "http://example.org" }.Validate().IsValid, Is.False);
    }
}
