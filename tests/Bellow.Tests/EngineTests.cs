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
        if(ctx.Request.Url.AbsolutePath == "/redirect") {
            ctx.Response.StatusCode = int.Parse(ctx.Request.QueryString["code"]!);
            ctx.Response.RedirectLocation = ctx.Request.QueryString["to"];
        }

        if(ctx.Request.Url.AbsolutePath == "/mislabeled") {
            ctx.Response.AddHeader("Content-Encoding", ctx.Request.QueryString["encoding"]!);
        }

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

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("br")]
    public async Task ReportsABodyThatIsNotReallyCompressed(string encoding) {
        using var engine = new HttpEngine(new Settings());

        var res = await engine.Send(new RequestSpec { Url = prefix + "mislabeled?encoding=" + encoding }, new Dictionary<string, string>(), CancellationToken.None);

        Assert.Equal(200, res.Status);
        Assert.Equal("The response says it's compressed, but its body couldn't be decompressed", res.Error);
        Assert.Contains(res.Headers, h => h.Key == "Content-Type");
    }

    async Task<ResponseData> Upload(string path) {
        using var engine = new HttpEngine(new Settings());
        var spec = new RequestSpec {
            Method = "POST",
            Url = prefix + "upload",
            Body = new BodySpec { Kind = BodyKind.Multipart, Fields = [new KeyValue("file", path) { IsFile = true }] }
        };

        return await engine.Send(spec, new Dictionary<string, string>(), CancellationToken.None);
    }

    [Fact]
    public async Task ReportsAnUploadThatIsAFolder() {
        var dir = Directory.CreateTempSubdirectory("bellow");
        try {
            var res = await Upload(dir.FullName);

            Assert.Equal($"Can't upload {dir.FullName} because it's a folder. Pick a file instead.", res.Error);
        } finally {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task ReportsAnUploadThatCannotBeRead() {
        // Windows has no file modes, and root can read everything
        if(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess) {
            return;
        }

        var file = Path.GetTempFileName();
        try {
            File.SetUnixFileMode(file, UnixFileMode.None);

            var res = await Upload(file);

            Assert.Contains(file, res.Error);
        } finally {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("<METHOD>")]
    [InlineData("GET /users")]
    [InlineData("{{method}}")]
    [InlineData(" ")]
    public async Task ReportsAMethodThatCannotBeSent(string method) {
        using var engine = new HttpEngine(new Settings());
        var res = await engine.Send(new RequestSpec { Method = method, Url = prefix }, new Dictionary<string, string>(), default);

        Assert.Equal(0, res.Status);
        Assert.Contains($"method \"{method.Trim().ToUpperInvariant()}\"", res.Error);
    }

    async Task<ResponseData> SendRedirected(int code, string to, string method = "GET", bool follow = true) {
        using var engine = new HttpEngine(new Settings { FollowRedirects = follow });
        var spec = new RequestSpec {
            Method = method,
            Url = $"{prefix}redirect?code={code}&to={Uri.EscapeDataString(to)}",
            Headers = [new KeyValue("X-Env", "dev")],
            Body = method == "GET" ? new BodySpec() : new BodySpec { Kind = BodyKind.Json, Text = "{\"a\": 1}" },
            Auth = new AuthSpec { Kind = AuthKind.Bearer, Token = "t0k" }
        };

        return await engine.Send(spec, new Dictionary<string, string>(), CancellationToken.None);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task KeepsAuthOnRedirectsWithinTheSameSite(int code) {
        var res = await SendRedirected(code, "/users/");
        var text = Encoding.UTF8.GetString(res.Body);

        Assert.Equal(200, res.Status);
        Assert.StartsWith("GET /users/", text);
        Assert.Contains("Authorization: Bearer t0k", text);
        Assert.Contains("X-Env: dev", text);
    }

    [Fact]
    public async Task DropsAuthOnRedirectsToAnotherSite() {
        using var other = new EngineTests();

        var res = await SendRedirected(302, other.prefix + "users/");
        var text = Encoding.UTF8.GetString(res.Body);

        Assert.Equal(200, res.Status);
        Assert.StartsWith("GET /users/", text);
        Assert.DoesNotContain("Authorization", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendsApiKeyAndCookieOnRedirectsOnlyToTheSameSite(bool sameSite) {
        using var other = new EngineTests();
        using var engine = new HttpEngine(new Settings());
        var to = (sameSite ? prefix : other.prefix) + "users/";
        var spec = new RequestSpec {
            Url = $"{prefix}redirect?code=302&to={Uri.EscapeDataString(to)}",
            Headers = [new KeyValue("Cookie", "sid=s3ss"), new KeyValue("X-Env", "dev")],
            Auth = new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "{{header}}", KeyValue = "k3y" }
        };

        var res = await engine.Send(spec, new Dictionary<string, string> { ["header"] = "X-Api-Key" }, CancellationToken.None);
        var text = Encoding.UTF8.GetString(res.Body);

        Assert.Equal(200, res.Status);
        Assert.StartsWith("GET /users/", text);
        Assert.Contains("X-Env: dev", text);
        Assert.Equal(sameSite, text.Contains("k3y"));
        Assert.Equal(sameSite, text.Contains("s3ss"));
    }

    [Theory]
    [InlineData(301, "GET")]
    [InlineData(302, "GET")]
    [InlineData(303, "GET")]
    [InlineData(307, "POST")]
    [InlineData(308, "POST")]
    public async Task RedirectedPostKeepsItsBodyOnlyWhenTheMethodStays(int code, string method) {
        var res = await SendRedirected(code, "/things/", "POST");
        var text = Encoding.UTF8.GetString(res.Body);

        Assert.StartsWith(method + " /things/", text);
        Assert.Equal(method == "POST", text.EndsWith("{\"a\": 1}"));
    }

    [Fact]
    public async Task ShowsTheRedirectWhenNotFollowing() {
        var res = await SendRedirected(302, "/users/", follow: false);

        Assert.Equal(302, res.Status);
        Assert.Contains(res.Headers, h => h.Key == "Location" && h.Value == "/users/");
    }

    [Theory]
    [InlineData("//host:x/")]
    [InlineData("//host:99999/")]
    [InlineData("//:80/")]
    [InlineData("//")]
    public async Task ShowsTheRedirectWhenItsAddressIsBroken(string to) {
        var res = await SendRedirected(302, to);

        Assert.Equal(302, res.Status);
        Assert.Null(res.Error);
        Assert.Contains(res.Headers, h => h.Key == "Location" && h.Value == to);
    }

    [Theory]
    [InlineData("http://x.io/a", "https://x.io/a", true)]
    [InlineData("https://x.io/a", "/b", true)]
    [InlineData("https://x.io/a", "https://api.x.io/a", false)]
    [InlineData("https://x.io/a", "https://x.io:8443/a", false)]
    public void RedirectSendsAuthOnlyToTheSameSite(string from, string to, bool sent) {
        var msg = new HttpRequestMessage(HttpMethod.Get, from);
        msg.Headers.TryAddWithoutValidation("Authorization", "Bearer t0k");
        var resp = new HttpResponseMessage(HttpStatusCode.Found);
        resp.Headers.TryAddWithoutValidation("Location", to);

        Assert.Equal(sent, Redirects.Next(msg, resp)!.Headers.Contains("Authorization"));
    }
}
