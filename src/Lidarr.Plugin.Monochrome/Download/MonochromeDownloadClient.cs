using FluentValidation.Results;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.RemotePathMappings;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeDownloadClient : DownloadClientBase<MonochromeClientSettings>
{
    private readonly IMonochromeProxy proxy;

    public MonochromeDownloadClient(IMonochromeProxy proxy,
        IConfigService configService,
        IDiskProvider diskProvider,
        IRemotePathMappingService remotePathMappingService,
        ILocalizationService localizationService,
        Logger logger)
        : base(configService, diskProvider, remotePathMappingService, localizationService, logger) => this.proxy = proxy;

    public override string Name => "Monochrome";
    public override string Protocol => nameof(MonochromeDownloadProtocol);

    public override Task<string> Download(RemoteAlbum remoteAlbum, IIndexer indexer)
    {
        var (releaseId, quality) = MonochromeProxy.ParseReleaseUrl(remoteAlbum.Release.DownloadUrl);
        return Task.FromResult(proxy.CreateJob(Settings, releaseId, quality).Id);
    }

    public override IEnumerable<DownloadClientItem> GetItems()
    {
        return proxy.GetJobs(Settings).Select(job =>
        {
            var item = MonochromeProxy.ToDownloadClientItem(job);
            item.DownloadClientInfo = DownloadClientItemClientInfo.FromDownloadClient(this, false);
            if (!string.IsNullOrWhiteSpace(item.OutputPath.ToString()))
                item.OutputPath = _remotePathMappingService?.RemapRemoteToLocal(Settings.Host, item.OutputPath) ?? item.OutputPath;
            return item;
        }).ToList();
    }

    public override void RemoveItem(DownloadClientItem item, bool deleteData)
    {
        if (deleteData) DeleteItemData(item);
        proxy.RemoveJob(Settings, item.DownloadId);
    }

    public override DownloadClientInfo GetStatus()
    {
        var settings = proxy.GetSettings(Settings);
        var root = new OsPath(settings.DownloadLocation);
        return new DownloadClientInfo
        {
            IsLocalhost = Settings.Host is "127.0.0.1" or "localhost",
            OutputRootFolders = [_remotePathMappingService?.RemapRemoteToLocal(Settings.Host, root) ?? root]
        };
    }

    protected override void Test(List<ValidationFailure> failures)
    {
        try
        {
            proxy.GetSettings(Settings);
        }
        catch (Exception ex)
        {
            failures.Add(new ValidationFailure(nameof(Settings.Host), $"Cannot reach Monochrome sidecar: {ex.Message}"));
        }
    }
}
