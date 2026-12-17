using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using NzbDrone.Core.Indexers;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Lidarr.Plugin.Monochrome;

public class PreviewHostTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task CatalogProbeOnly(bool valid)
    {
        using var key = RSA.Create(2048);
        var csr = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
        await using var app = builder.Build();
        var paths = new List<string>();
        app.Run(ctx =>
        {
            paths.Add(ctx.Request.Path);
            return ctx.Response.WriteAsync(valid ? """{"artists":[{"id":"a","name":"Test"}]}""" : "{\"private\":\"secret\"}");
        });
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, peer, _, _) => peer?.Thumbprint == cert.Thumbprint
        });
        var indexer = new MonochromeIndexer(http)
        {
            Definition = new IndexerDefinition
            {
                Settings = new MonochromeSettings { BaseUrl = app.Urls.Single() + "/catalog" }
            }
        };
        var result = indexer.Test();
        Assert.That(paths, Is.EqualTo(new[] { "/catalog/search/artists" }));
        Assert.That(result.IsValid, Is.EqualTo(valid));
        Assert.That(result.ToString(), Does.Not.Contain("secret"));
    }
}
