using System.Net;
using System.Net.Sockets;
using System.Text;
using Bellow.Core;

namespace Bellow.Tests;

public class WsClientTests : IDisposable {
    readonly HttpListener listener = new();
    readonly TaskCompletionSource<(string Path, WebHeaderCollection Headers)> handshake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly string url;

    public WsClientTests() {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        url = $"ws://127.0.0.1:{port}/chat?room=1";
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(Accept);
    }

    async Task Accept() {
        try {
            var ctx = await listener.GetContextAsync();
            handshake.TrySetResult((ctx.Request.Url!.PathAndQuery, new WebHeaderCollection { ctx.Request.Headers }));
            await ctx.AcceptWebSocketAsync(null);
        } catch(Exception e) {
            handshake.TrySetException(e);
        }
    }

    public void Dispose() {
        listener.Stop();
        listener.Close();
    }

    async Task<(string Path, WebHeaderCollection Headers)> Connect(AuthSpec auth, List<WsMessage> log, params KeyValue[] headers) {
        await using var ws = new WsClient();
        ws.Message += log.Add;
        var vars = new Dictionary<string, string> { ["user"] = "ann", ["secret"] = "k3y" };
        await ws.Connect(new RequestSpec { Url = url, Auth = auth, Headers = [.. headers] }, vars, new Settings { TimeoutSeconds = 10 });
        Assert.True(ws.Connected, string.Join("\n", log.Select(m => m.Text)));

        return await handshake.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task SendsBearerToken() {
        var (path, headers) = await Connect(new AuthSpec { Kind = AuthKind.Bearer, Token = "{{secret}}" }, []);

        Assert.Equal("/chat?room=1", path);
        Assert.Equal("Bearer k3y", headers["Authorization"]);
    }

    [Fact]
    public async Task SendsBasicLoginOverATypedHeader() {
        var auth = new AuthSpec { Kind = AuthKind.Basic, Username = "{{user}}", Password = "{{secret}}" };
        var (_, headers) = await Connect(auth, [], new KeyValue("authorization", "old"), new KeyValue("X-Env", "dev"));

        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("ann:k3y")), headers["Authorization"]);
        Assert.Equal("dev", headers["X-Env"]);
    }

    [Fact]
    public async Task SendsApiKeyHeader() {
        var (path, headers) = await Connect(new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "X-Api-Key", KeyValue = "{{secret}}" }, []);

        Assert.Equal("/chat?room=1", path);
        Assert.Equal("k3y", headers["X-Api-Key"]);
    }

    [Fact]
    public async Task SendsApiKeyInTheQueryWithoutLoggingIt() {
        var log = new List<WsMessage>();
        var auth = new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "key", KeyValue = "{{secret}}", KeyPlace = ApiKeyPlace.Query };
        var (path, _) = await Connect(auth, log);

        Assert.Equal("/chat?room=1&key=k3y", path);
        Assert.Equal("Connected to " + url, log[0].Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReportsABadHeaderNameInsteadOfThrowing(bool typed) {
        await using var ws = new WsClient();
        var log = new List<WsMessage>();
        var closed = false;
        ws.Message += log.Add;
        ws.Closed += () => closed = true;
        var spec = new RequestSpec { Url = url };
        if(typed) {
            spec.Headers = [new KeyValue("Api Key", "k3y")];
        } else {
            spec.Auth = new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "Api Key", KeyValue = "k3y" };
        }

        await ws.Connect(spec, new Dictionary<string, string>(), new Settings { TimeoutSeconds = 10 });

        Assert.False(ws.Connected);
        Assert.True(closed);
        Assert.Equal(WsDirection.Error, Assert.Single(log).Direction);
    }

    [Fact]
    public async Task ClosingWhileConnectingGivesUpQuietly() {
        var stalled = new TcpListener(IPAddress.Loopback, 0);
        stalled.Start();
        try {
            await using var ws = new WsClient();
            var log = new List<WsMessage>();
            ws.Message += log.Add;
            var settings = new Settings { TimeoutSeconds = 10 };
            var vars = new Dictionary<string, string>();
            var connect = ws.Connect(new RequestSpec { Url = "ws://" + stalled.LocalEndpoint }, vars, settings);
            using var peer = await stalled.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(connect.IsCompleted);

            await ws.Close();
            await connect.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(ws.Connected);
            Assert.Empty(log);

            await ws.Connect(new RequestSpec { Url = url }, vars, settings);
            Assert.True(ws.Connected);
        } finally {
            stalled.Stop();
        }
    }
}
