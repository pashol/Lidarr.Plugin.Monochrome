using FluentValidation.Results;
using NLog;
using HttpRequest = NzbDrone.Common.Http.HttpRequest;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeIndexer : IndexerBase<MonochromeSettings>
{
    private static readonly HttpClient Transport = MonochromeCatalogClient.CreateTransport();
    private readonly HttpClient http;

    public MonochromeIndexer(IIndexerStatusService status, IConfigService config, IParsingService parser, Logger logger)
        : base(status, config, parser, logger) => http = Transport;

    internal MonochromeIndexer(HttpClient client) : base(null!, null!, null!, LogManager.GetCurrentClassLogger()) => http = client;
    public override string Name => "Monochrome (catalog test only)";
    public override string Protocol => nameof(MonochromeDownloadProtocol);
    public override bool SupportsRss => false;
    public override bool SupportsSearch => false;

    // ReleaseInfo has no server-enforced preview-only flag on this host.
    private static Task<IList<ReleaseInfo>> Withhold(bool interactive)
    {
        if (PreviewPolicy.CanPublish(interactive, verifiedHostProtection: false))
            throw new NotSupportedException("Preview publication requires a verified host contract.");
        return Task.FromResult<IList<ReleaseInfo>>([]);
    }
    public override Task<IList<ReleaseInfo>> FetchRecent() => Withhold(false);
    public override Task<IList<ReleaseInfo>> Fetch(AlbumSearchCriteria searchCriteria) => Withhold(searchCriteria.InteractiveSearch);
    public override Task<IList<ReleaseInfo>> Fetch(ArtistSearchCriteria searchCriteria) => Withhold(searchCriteria.InteractiveSearch);
    public override HttpRequest GetDownloadRequest(string link) => throw new NotSupportedException("Downloads disabled.");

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
