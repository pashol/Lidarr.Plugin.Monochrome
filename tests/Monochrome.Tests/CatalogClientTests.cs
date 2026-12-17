using Microsoft.Extensions.Time.Testing;
using System.Net;
using System.Net.Http.Headers;

namespace Lidarr.Plugin.Monochrome;

public class CatalogClientTests
{
    private ScriptedHandler handler=null!;
    private HttpClient http=null!;
    private MonochromeCatalogClient client=null!;
    [SetUp] public void Init()
    {
        handler=new();
        http=new(handler);
        client=new(http,new(),TimeProvider.System);
    }
    [TearDown] public void Close()=>http.Dispose();
    private Task<IReadOnlyList<Hit>> Search(string q="a")=>client.SearchAsync(Kind.Track,q,25,default);

    [Test] public async Task EncodesIdAndRejectsTraversal()
    {
        handler.Respond=(_,_)=>new(HttpStatusCode.NotFound);
        Assert.That(await client.GetAsync(Kind.Track,"x:a/b",default),Is.Null);
        Assert.ThrowsAsync<ArgumentException>(()=>client.GetAsync(Kind.Track,"..",default));
        Assert.That(handler.Requests.Single().AbsolutePath,Is.EqualTo("/catalog/tracks/x%3Aa%2Fb"));
    }
    [Test] public async Task LimitsConcurrency()
    {
        handler.Delay=25;
        await Task.WhenAll(Enumerable.Range(0,8).Select(i=>Search(i.ToString())));
        Assert.That(handler.PeakConcurrency,Is.EqualTo(2));
    }
    [Test] public async Task RetriesGatewayFailures()
    {
        handler.Respond=(_,n)=>n<3?new((HttpStatusCode)(504-n)):ScriptedHandler.Json("""{"tracks":[]}""");
        Assert.That(await Search(),Is.Empty);
        Assert.That(handler.Attempts,Is.EqualTo(3));
    }
    [Test] public async Task LongRetryAfterCannotRetryEarly()
    {
        handler.Respond=(_,_)=>new(HttpStatusCode.TooManyRequests){Headers={RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(90))}};
        using var cancel=new CancellationTokenSource(100);
        Assert.CatchAsync<OperationCanceledException>(()=>client.SearchAsync(Kind.Track,"a",25,cancel.Token));
        Assert.That(handler.Attempts,Is.EqualTo(1));
        await Task.CompletedTask;
    }
    [TestCase(401)][TestCase(403)][TestCase(302)][TestCase(404)]
    public void RefusesErrors(int status)
    {
        handler.Respond=(_,_)=>new((HttpStatusCode)status){Headers={Location=new Uri("https://example.org")}};
        Assert.ThrowsAsync<HttpRequestException>(()=>Search());
        Assert.That(handler.Attempts,Is.EqualTo(1));
    }
    [TestCase("bad")][TestCase("{}")][TestCase("""{"tracks":[{}]}""")]
    public void RejectsInvalidData(string data)
    {
        handler.Respond=(_,_)=>ScriptedHandler.Json(data);
        Assert.ThrowsAsync<InvalidDataException>(()=>Search());
    }
    [Test] public void TimeoutAndCancellation()
    {
        handler.Delay=Timeout.Infinite;
        client=new(http,new(Timeout:TimeSpan.FromMilliseconds(30),Retries:0),TimeProvider.System);
        Assert.ThrowsAsync<TimeoutException>(()=>Search());
        Assert.CatchAsync<OperationCanceledException>(()=>client.SearchAsync(Kind.Track,"b",25,new(true)));
        Assert.That(handler.Attempts,Is.EqualTo(1));
    }
    [Test] public async Task ExpiresAfterFiveMinutes()
    {
        var time=new FakeTimeProvider();
        client=new(http,new(),time);
        await Search();
        time.Advance(TimeSpan.FromMinutes(4));
        await Search();
        time.Advance(TimeSpan.FromMinutes(2));
        await Search();
        Assert.That(handler.Attempts,Is.EqualTo(2));
    }
    [TestCase("http://example.org")][TestCase("https://user@example.org")][TestCase("https://example.org?a=b")][TestCase("https://example.org/#x")]
    public void InvalidBase(string url)=>Assert.Throws<ArgumentException>(()=>new MonochromeCatalogClient(http,new(new Uri(url)),TimeProvider.System));
}
