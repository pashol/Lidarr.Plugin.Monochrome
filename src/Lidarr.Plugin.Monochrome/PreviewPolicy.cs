namespace Lidarr.Plugin.Monochrome;

internal static class PreviewPolicy
{
    public static bool CanPublish(bool interactive, bool verifiedHostProtection) =>
        interactive && verifiedHostProtection;
}
