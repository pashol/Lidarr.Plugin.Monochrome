using FluentValidation.Results;
using NLog;
using HttpRequest = NzbDrone.Common.Http.HttpRequest;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Music;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeIndexer : IndexerBase<MonochromeSettings>
{
    private static readonly HttpClient Transport = MonochromeCatalogClient.CreateTransport();
    private readonly HttpClient http;

    private readonly ITrackService? trackService;

    public MonochromeIndexer(IIndexerStatusService status, IConfigService config, IParsingService parser, Logger logger, ITrackService tracks)
        : base(status, config, parser, logger) => (http, trackService) = (Transport, tracks);

    internal MonochromeIndexer(HttpClient client) : base(null!, null!, null!, LogManager.GetCurrentClassLogger()) => http = client;
    public override string Name => "Monochrome";
    public override string Protocol => nameof(MonochromeDownloadProtocol);
    public override bool SupportsRss => false;
    public override bool SupportsSearch => true;

    public override Task<IList<ReleaseInfo>> FetchRecent() => Task.FromResult<IList<ReleaseInfo>>([]);

    public override async Task<IList<ReleaseInfo>> Fetch(AlbumSearchCriteria searchCriteria)
    {
        var wanted = ReleasePublisher.WantedFromAlbum(searchCriteria, trackService: trackService);
        var result = await CreateSearch().FindAsync(Kind.Release, wanted, CancellationToken.None);
        return Publish(result, searchCriteria.InteractiveSearch, wanted);
    }

    public override async Task<IList<ReleaseInfo>> Fetch(ArtistSearchCriteria searchCriteria)
    {
        var releases = new List<ReleaseInfo>();
        var search = CreateSearch();
        foreach (var album in searchCriteria.Albums ?? [])
        {
            var albumCriteria = new AlbumSearchCriteria
            {
                Artist = searchCriteria.Artist,
                Albums = searchCriteria.Albums,
                Tracks = searchCriteria.Tracks
            };
            var wanted = ReleasePublisher.WantedFromAlbum(albumCriteria, album, trackService);
            var result = await search.FindAsync(Kind.Artist, wanted, CancellationToken.None);
            releases.AddRange(Publish(result, searchCriteria.InteractiveSearch, wanted));
        }
        return releases;
    }

    // Downloads are handled by MonochromeDownloadClient via the shared protocol.
    public override HttpRequest GetDownloadRequest(string link) => throw new NotSupportedException("Use the Monochrome download client.");

    private CatalogSearch CreateSearch() =>
        new(new MonochromeCatalogClient(http, Settings.Options(), TimeProvider.System),
            new MonochromeReleaseMatcher(), TimeProvider.System);

    private IList<ReleaseInfo> Publish(SearchResult result, bool interactive, Detail wanted)
    {
        string[] qualities = Settings.Quality == "auto" ? ["lossless", "high"] : [Settings.Quality];
        var catalog = Settings.Options().Validate();
        var releases = new List<ReleaseInfo>();
        foreach (var candidate in ReleasePublisher.Publishable(result, interactive))
        foreach (var quality in qualities)
        {
            // Lidarr compares the parsed album title case-sensitively against the search criteria.
            var release = ReleasePublisher.ToReleaseInfo(candidate with { Title = wanted.Title }, quality, catalog);
            release.IndexerId = Definition.Id;
            release.Indexer = Name;
            releases.Add(release);
        }
        return releases;
    }

    protected override async Task Test(List<ValidationFailure> failures)
    {
        var validation = Settings.Validate();
        if (!validation.IsValid)
        {
            failures.AddRange(validation.Errors);
            return;
        }
        try
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var client = new MonochromeCatalogClient(http, Settings.Options(), TimeProvider.System);
            await client.SearchAsync(Kind.Artist, "Fred V", 1, budget.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException or InvalidDataException)
        {
            failures.Add(new(nameof(Settings.BaseUrl), "Catalog unavailable or invalid response. Check access and API compatibility."));
        }
    }
}
