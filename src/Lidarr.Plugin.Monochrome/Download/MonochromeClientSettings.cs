using FluentValidation.Results;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace Lidarr.Plugin.Monochrome;

public sealed class MonochromeClientSettings : IProviderConfig
{
    public MonochromeClientSettings()
    {
        Host = "monochrome-sidecar";
        Port = 7331;
    }

    [FieldDefinition(0, Label = "Host", HelpText = "Sidecar host (container name in the Docker stack)")]
    public string Host { get; set; }

    [FieldDefinition(1, Label = "Port", Type = FieldType.Number)]
    public int Port { get; set; }

    [FieldDefinition(2, Label = "Sidecar token", Type = FieldType.Textbox, HelpText = "Bearer token; must match SIDECAR_TOKEN of the sidecar. Leave empty only if the sidecar runs without auth.")]
    public string Token { get; set; }

    public string BaseUri() => $"http://{Host}:{Port}";

    public NzbDroneValidationResult Validate()
    {
        var failures = new List<ValidationFailure>();
        if (string.IsNullOrWhiteSpace(Host) || Host.Contains("://") || Host.Any(char.IsWhiteSpace))
            failures.Add(new ValidationFailure(nameof(Host), "Use a plain host name without scheme."));
        if (Port is < 1 or > 65535)
            failures.Add(new ValidationFailure(nameof(Port), "Port must be between 1 and 65535."));
        return new NzbDroneValidationResult(failures);
    }
}
