namespace Lidarr.Plugin.Monochrome;

public class PreviewPolicyTests
{
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    public void PublishRequiresBoth(bool interactive, bool protection, bool expected) =>
        Assert.That(PreviewPolicy.CanPublish(interactive, protection), Is.EqualTo(expected));
}
