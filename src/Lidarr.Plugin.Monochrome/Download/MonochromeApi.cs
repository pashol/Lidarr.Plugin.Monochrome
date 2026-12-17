namespace Lidarr.Plugin.Monochrome;

public sealed class SidecarJob
{
    public string Id { get; set; }
    public string ReleaseId { get; set; }
    public string Quality { get; set; }
    public string Title { get; set; }
    public string Artist { get; set; }
    public string Status { get; set; }
    public int Progress { get; set; }
    public long TotalSize { get; set; }
    public long RemainingSize { get; set; }
    public string OutputPath { get; set; }
    public string Error { get; set; }
    public string CreatedAt { get; set; }
    public string UpdatedAt { get; set; }
}

public sealed class SidecarJobsResponse
{
    public List<SidecarJob> Jobs { get; set; } = [];
}

public sealed class SidecarSettingsResponse
{
    public string DownloadLocation { get; set; }
}

internal sealed class CreateJobRequest
{
    public string ReleaseId { get; set; }
    public string Quality { get; set; }
}
