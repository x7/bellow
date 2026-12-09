using System.Net;
using System.Net.Sockets;
using System.Text;
using Bellow.Core;

namespace Bellow.Tests;

public class EngineTests : IDisposable {
    readonly HttpListener listener = new();
    readonly string prefix;

    public EngineTests() {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        _ = Task.Run(Serve);
    }

    async Task Serve() {
        while(listener.IsListening) {
            HttpListenerContext ctx;
            try {
                ctx = await listener.GetContextAsync();
            } catch(Exception) {
                return;
            }

            await Echo(ctx);
        }
    }

    static async Task Echo(HttpListenerContext ctx) {
        using var reader = new StreamReader(ctx.Request.InputStream);
        var body = await reader.ReadToEndAsync();
        var headers = string.Join("\n", ctx.Request.Headers.AllKeys.Select(k => $"{k}: {ctx.Request.Headers[k]}"));
        var text = $"{ctx.Request.HttpMethod} {ctx.Request.Url!.PathAndQuery}\n{headers}\n\n{body}";
        var bytes = Encoding.UTF8.GetBytes(text);

        ctx.Response.StatusCode = ctx.Request.Url.AbsolutePath == "/missing" ? 404 : 200;
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    public void Dispose() {
        listener.Stop();
        listener.Close();
    }

    [Fact]
    public async Task SendsResolvedRequestWithAuthAndBody() {
        using var engine = new HttpEngine(new Settings());
        var spec = new RequestSpec {
            Method = "post",
            Url = "{{base}}/things?x=1",
            Headers = [new KeyValue("X-Env", "{{env}}"), new KeyValue("X-Skip", "no", false)],
            Body = new BodySpec { Kind = BodyKind.Json, Text = "{\"env\": \"{{env}}\"}" },
            Auth = new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "key", KeyValue = "k1", KeyPlace = ApiKeyPlace.Query }
        };
        var vars = new Dictionary<string, string> { ["base"] = prefix.TrimEnd('/'), ["env"] = "dev" };

        var res = await engine.Send(spec, vars, CancellationToken.None);
        var text = Encoding.UTF8.GetString(res.Body);

        Assert.True(res.Ok, res.Error);
        Assert.Equal(200, res.Status);
        Assert.StartsWith("POST /things?x=1&key=k1", text);
        Assert.Contains("X-Env: dev", text);
        Assert.DoesNotContain("X-Skip", text);
        Assert.Contains("Content-Type: application/json; charset=utf-8", text);
        Assert.EndsWith("{\"env\": \"dev\"}", text);
        Assert.Contains(res.SentHeaders, h => h.Key == "User-Agent");
    }

    [Fact]
    public async Task ReportsStatusAndConnectionErrors() {
        using var engine = new HttpEngine(new Settings { TimeoutSeconds = 5 });
        var vars = new Dictionary<string, string>();

        var missing = await engine.Send(new RequestSpec { Url = prefix + "missing" }, vars, CancellationToken.None);
        var refused = await engine.Send(new RequestSpec { Url = "http://127.0.0.1:1/" }, vars, CancellationToken.None);
        var empty = await engine.Send(new RequestSpec { Url = "  " }, vars, CancellationToken.None);

        Assert.Equal(404, missing.Status);
        Assert.False(refused.Ok);
        Assert.Contains("refused", refused.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Enter a URL first", empty.Error);

        var unknown = await engine.Send(new RequestSpec { Url = "{{base}}/x" }, vars, CancellationToken.None);
        Assert.StartsWith("The URL uses {{base}}", unknown.Error);

        var typo = await engine.Send(new RequestSpec { Url = "htps://google.com" }, vars, CancellationToken.None);
        Assert.Equal("Can't send htps:// URLs. Use http:// or https://", typo.Error);
    }
}
