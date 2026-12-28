using System.Net.WebSockets;
using System.Text;

namespace Bellow.Core;

public enum WsDirection { Sent, Received, Info, Error }

public record WsMessage(DateTime At, WsDirection Direction, string Text, bool Binary = false);

public class WsClient : IAsyncDisposable {
    ClientWebSocket? socket;
    CancellationTokenSource? cts;

    public event Action<WsMessage>? Message;
    public event Action? Closed;

    public bool Connected => socket?.State == WebSocketState.Open;

    public async Task Connect(RequestSpec spec, IReadOnlyDictionary<string, string> vars, Settings settings) {
        await Close();

        var url = Variables.Resolve(spec.Url.Trim(), vars);
        if(!Urls.HasScheme(url)) {
            url = "ws://" + url;
        }

        var ws = new ClientWebSocket();
        socket = ws;
        if(!settings.VerifyTls) {
            ws.Options.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        cts = new CancellationTokenSource();
        var token = cts.Token;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));

        try {
            SetHeaders(ws.Options, spec, vars);
            await ws.ConnectAsync(new Uri(HttpEngine.WithQueryAuth(url, spec.Auth, vars)), timeout.Token);
        } catch(Exception) when (socket != ws) {
            ws.Dispose();
            return;
        } catch(Exception e) when (e is WebSocketException or OperationCanceledException or UriFormatException or ArgumentException) {
            Emit(WsDirection.Error, e is OperationCanceledException ? "Connection timed out" : e.Message);
            ws.Dispose();
            socket = null;
            Closed?.Invoke();

            return;
        }

        if(socket != ws) {
            return;
        }

        Emit(WsDirection.Info, "Connected to " + url);
        _ = Task.Run(() => ReceiveLoop(ws, token));
    }

    static void SetHeaders(ClientWebSocketOptions options, RequestSpec spec, IReadOnlyDictionary<string, string> vars) {
        foreach(var h in spec.Headers.Where(h => h.Enabled && h.Key.Length > 0)) {
            options.SetRequestHeader(Variables.Resolve(h.Key, vars), Variables.Resolve(h.Value, vars));
        }

        var auth = HttpEngine.AuthHeader(spec.Auth, vars);
        if(auth != null) {
            options.SetRequestHeader(auth.Key, auth.Value);
        }
    }

    public async Task Send(string text) {
        if(socket == null || !Connected) {
            return;
        }

        await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        Emit(WsDirection.Sent, text);
    }

    async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct) {
        try {
            await Pump(ws, ct);
        } catch(Exception e) when (e is WebSocketException or OperationCanceledException) {
            if(!ct.IsCancellationRequested) {
                Emit(WsDirection.Error, e.Message);
            }
        }

        Closed?.Invoke();
    }

    async Task Pump(ClientWebSocket ws, CancellationToken ct) {
        var buf = new byte[64 * 1024];
        using var msg = new MemoryStream();
        while(ws.State == WebSocketState.Open && !ct.IsCancellationRequested) {
            var res = await ws.ReceiveAsync(buf, ct);
            if(res.MessageType == WebSocketMessageType.Close) {
                Emit(WsDirection.Info, CloseText(res));
                return;
            }

            msg.Write(buf, 0, res.Count);
            if(res.EndOfMessage) {
                EmitData(msg.ToArray(), res.MessageType == WebSocketMessageType.Binary);
                msg.SetLength(0);
            }
        }
    }

    static string CloseText(WebSocketReceiveResult res) {
        var detail = $"{(int?)res.CloseStatus} {res.CloseStatusDescription}".Trim();

        return detail.Length == 0 ? "Server closed the connection" : $"Server closed the connection ({detail})";
    }

    void EmitData(byte[] data, bool binary) {
        if(binary) {
            Message?.Invoke(new WsMessage(DateTime.Now, WsDirection.Received, Format.HexDump(data, 4096), true));
            return;
        }

        Emit(WsDirection.Received, Encoding.UTF8.GetString(data));
    }

    void Emit(WsDirection dir, string text) {
        Message?.Invoke(new WsMessage(DateTime.Now, dir, text));
    }

    public async Task Close() {
        var ws = socket;
        socket = null;
        if(ws == null) {
            return;
        }

        cts?.Cancel();
        if(ws.State == WebSocketState.Open) {
            using var t = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", t.Token).ContinueWith(_ => { });
            Emit(WsDirection.Info, "Disconnected");
        }

        ws.Dispose();
    }

    public async ValueTask DisposeAsync() {
        await Close();
        GC.SuppressFinalize(this);
    }
}
