using Microsoft.Extensions.Time.Testing;
using System.Net;
namespace Lidarr.Plugin.Monochrome;

internal class CatalogSearchTests
{
    private const string Release = """
        {"releaseId":"r1","title":"Misbehaviour","artistNames":["Fred V"],"explicit":false,
         "releaseType":"SINGLE","discCount":1,"trackCount":1,"upc":"5061002408183",
         "tracks":[{"discNumber":1,"trackNumber":1,"isrc":"GBCJY2601082"}]}
        """;
    private static readonly string Pair = $$"""{"releases":[{{Release}},{{Release}},{{Release.Replace("r1","r2")}}]}""";

    private static async Task<SearchResult> Run(Kind kind, Func<string,HttpResponseMessage> respond, FakeTimeProvider? time=null)
    {
        var clock=time ?? new();
        using var http=new HttpClient(new ScriptedHandler {Respond=(uri,_)=>respond(uri.AbsolutePath)});
        var search=new CatalogSearch(new(http,new(),clock),new(),clock);
        return await search.FindAsync(kind,CatalogExamples.Single,default);
    }

    [Test] public async Task KeepsOrderAndDeduplicates()
    {
        var result=await Run(Kind.Release,p=>ScriptedHandler.Json(p switch
        {
            "/catalog/search/releases"=>Pair,
            "/catalog/releases/r1"=>Release,
            "/catalog/releases/r2"=>Release.Replace("r1","r2"),
            _=>throw new AssertionException(p)
        }));
        Assert.That(result.Candidates.Select(x=>x.Id),Is.EqualTo(new[]{"r1","r2"}));
        Assert.That(result.Match.Status,Is.EqualTo(Status.Ambiguous));
    }
    [TestCase(Kind.Artist)][TestCase(Kind.Track)][TestCase(Kind.Release)]
    public async Task FindsSingle(Kind kind)
    {
        var result=await Run(kind,p=>ScriptedHandler.Json(p switch
        {
            "/catalog/search/artists"=>"""{"artists":[{"name":"Fred V","id":"a"}]}""",
            "/catalog/artists/a"=>"""{"artist":{"id":"a","name":"Fred V"},"albums":[],"singles":[{"id":"r1"}]}""",
            "/catalog/search/releases"=>"""{"releases":[]}""",
            "/catalog/search/tracks"=>"""{"tracks":[{"id":"t","artistNames":["Fred V"],"title":"Misbehaviour","releaseId":"r1"}]}""",
            "/catalog/releases/r1"=>Release,
            _=>throw new AssertionException(p)
        }));
        Assert.That(result.Match.Status,Is.EqualTo(Status.Exact));
        var output=DiagnosticReport.Render(result);
        TestContext.WriteLine(output);
        Assert.That(output,Does.Contain("Audioqualität: unbekannt · Download: gesperrt"));
    }
    [TestCase(false)][TestCase(true)]
    public async Task IncompleteSearchNeverExact(bool timeout)
    {
        var time=new FakeTimeProvider();
        var result=await Run(Kind.Release,p=>
        {
            if(p.EndsWith("r2"))
            {
                if(timeout) time.Advance(TimeSpan.FromSeconds(46));
                return new HttpResponseMessage(timeout?HttpStatusCode.ServiceUnavailable:HttpStatusCode.NotFound);
            }
            return ScriptedHandler.Json(p.EndsWith("r1")?Release:Pair);
        },time);
        Assert.That(result.Complete,Is.False);
        Assert.That(result.Match.Status,Is.Not.EqualTo(Status.Exact));
    }
}
