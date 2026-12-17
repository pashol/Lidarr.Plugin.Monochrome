using NzbDrone.Core.Blocklisting;
using NzbDrone.Core.Download;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Parser.Model;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeBlocklist : IBlocklistForProtocol
{
    private readonly IBlocklistRepository blocklists;

    public MonochromeBlocklist(IBlocklistRepository blocklists) => this.blocklists = blocklists;

    public string Protocol => nameof(MonochromeDownloadProtocol);

    public bool IsBlocklisted(int artistId, ReleaseInfo release)
    {
        if (string.IsNullOrWhiteSpace(release.Guid)) return false;
        return blocklists.BlocklistedByTorrentInfoHash(artistId, release.Guid)
            .Any(b => string.Equals(b.TorrentInfoHash, release.Guid, StringComparison.InvariantCultureIgnoreCase));
    }

    public Blocklist GetBlocklist(DownloadFailedEvent message)
    {
        return new Blocklist
        {
            ArtistId = message.ArtistId,
            AlbumIds = message.AlbumIds,
            SourceTitle = message.SourceTitle,
            Quality = message.Quality,
            Date = DateTime.UtcNow,
            PublishedDate = DateTime.Parse(message.Data.GetValueOrDefault("publishedDate")),
            Size = long.Parse(message.Data.GetValueOrDefault("size", "0")),
            Indexer = message.Data.GetValueOrDefault("indexer"),
            Protocol = message.Data.GetValueOrDefault("protocol"),
            Message = message.Message,
            TorrentInfoHash = message.Data.GetValueOrDefault("guid")
        };
    }
}
