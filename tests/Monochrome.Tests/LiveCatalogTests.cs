namespace Lidarr.Plugin.Monochrome;

public class LiveCatalogTests
{
    [Test, Explicit("Requires separate approval for live catalog access")]
    public async Task ReferenceRecording()
    {
        if (Environment.GetEnvironmentVariable("MONOCHROME_LIVE_CATALOG")!="1") Assert.Ignore("Live requests disabled");
        using var http=MonochromeCatalogClient.CreateTransport();
        var search=new CatalogSearch(new(http,new(),TimeProvider.System),new(),TimeProvider.System);
        var result=await search.FindAsync(Kind.Track,CatalogExamples.Single,default);
        Assert.That(result.Candidates.Any(x=>x.Tracks?.Any(t=>t.Isrc=="GBCJY2601082")==true),Is.True);
    }
}
