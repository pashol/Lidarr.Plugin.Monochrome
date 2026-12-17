using System.Reflection;

namespace Lidarr.Plugin.Monochrome;

public class HostContractTests
{
    [Test]
    public void HostSupportsBothSearchTypes()
    {
        var root = Environment.GetEnvironmentVariable("LIDARR_ROOT");
        if (root is null) Assert.Ignore("Set LIDARR_ROOT to extracted hotio assemblies.");
        var core = Assembly.LoadFrom(Path.Combine(root!, "Lidarr.Core.dll"));
        Assert.That(core.GetName().Version!.ToString(), Is.EqualTo("3.1.2.4913"));
        var fetch = core.GetType("NzbDrone.Core.Indexers.IIndexer", true)!.GetMethods()
            .Where(m => m.Name == "Fetch").Select(m => m.GetParameters().Single().ParameterType).ToArray();
        Assert.That(fetch.Select(t => t.Name), Is.EquivalentTo(new[] { "AlbumSearchCriteria", "ArtistSearchCriteria" }));
        Assert.That(fetch.All(t => t.GetProperty("InteractiveSearch")?.PropertyType == typeof(bool)), Is.True);
    }
}
