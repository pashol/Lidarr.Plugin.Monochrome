using FluentValidation.Results;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Validation;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeSettings : IIndexerSettings
{
    [FieldDefinition(0, Label = "Catalog URL", HelpText = "Monochrome catalog base URL.")]
    public string BaseUrl { get; set; } = CatalogOptions.DefaultUrl;
    [FieldDefinition(1, Label = "Timeout (seconds)", Type = FieldType.Number)]
    public int TimeoutSeconds { get; set; } = 15;
    [FieldDefinition(2, Label = "Retries", Type = FieldType.Number)]
    public int Retries { get; set; } = 2;
    [FieldDefinition(3, Label = "Quality", HelpText = "auto: let Lidarr choose FLAC or MP3 320 using the artist profile. To restrict results, enter lossless, high or low.")]
    public string Quality { get; set; } = "auto";
    public int? EarlyReleaseLimit { get; set; }
    internal CatalogOptions Options() => new(new Uri(BaseUrl, UriKind.Absolute), TimeSpan.FromSeconds(TimeoutSeconds), Retries);

    public NzbDroneValidationResult Validate()
    {
        var errors = new List<ValidationFailure>();
        if (TimeoutSeconds is < 1 or > 45) errors.Add(new(nameof(TimeoutSeconds), "Use 1–45 seconds."));
        if (Retries is < 0 or > 2) errors.Add(new(nameof(Retries), "Use 0–2 retries."));
        if (Quality is not ("auto" or "lossless" or "high" or "low"))
            errors.Add(new ValidationFailure(nameof(Quality), "Use auto, lossless, high or low."));
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Query.Length + uri.Fragment.Length + uri.UserInfo.Length != 0)
            errors.Add(new(nameof(BaseUrl), "Use an HTTPS catalog URL without credentials, query or fragment."));
        return new(errors);
    }
}
