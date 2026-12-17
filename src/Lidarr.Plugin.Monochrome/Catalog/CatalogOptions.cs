namespace Lidarr.Plugin.Monochrome;

internal sealed record CatalogOptions(Uri? BaseUri = null, TimeSpan? Timeout = null, int Retries = 2)
{
    public const string DefaultUrl = "https://conductor.monochrome.st/catalog";
    public Uri Validate()
    {
        var uri = BaseUri ?? new Uri(DefaultUrl);
        if (!uri.IsAbsoluteUri || uri.Scheme != "https" || uri.UserInfo.Length + uri.Fragment.Length + uri.Query.Length != 0 ||
            Retries is < 0 or > 2 || Timeout?.TotalMilliseconds is <= 0 or > 45000)
            throw new ArgumentException("Invalid catalog configuration.");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }
}
