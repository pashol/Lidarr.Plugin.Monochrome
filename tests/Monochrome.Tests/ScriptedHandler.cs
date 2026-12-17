using System.Net;
using System.Collections.Concurrent;

namespace Lidarr.Plugin.Monochrome;

internal sealed class ScriptedHandler : HttpMessageHandler
{
    internal Func<Uri,int,HttpResponseMessage> Respond = (_,_) => Json("""{"tracks":[]}""");
    internal static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK){Content=new StringContent(body)};
    internal ConcurrentQueue<Uri> Requests = new();
    internal int Attempts => Requests.Count;
    internal int PeakConcurrency;
    internal int Delay;
    private int active;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri=request.RequestUri!;
        Requests.Enqueue(uri);
        lock(Requests) PeakConcurrency=Math.Max(PeakConcurrency,++active);
        try
        {
            if(Delay!=0) await Task.Delay(Delay,ct);
            return Respond(uri,Attempts);
        }
        finally { lock(Requests) active--; }
    }
}
