using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Bellow.Core;

public class ResponseData {
    public int Status { get; set; }
    public string Reason { get; set; } = "";
    public string Version { get; set; } = "";
    public string Method { get; set; } = "";
    public string Url { get; set; } = "";
    public List<KeyValue> Headers { get; set; } = [];
    public List<KeyValue> SentHeaders { get; set; } = [];
    public byte[] Body { get; set; } = [];
    public string ContentType { get; set; } = "";
    public TimeSpan Waiting { get; set; }
    public TimeSpan Total { get; set; }
    public string? Error { get; set; }

    public bool Ok => Error == null;
    public TimeSpan Download => Total - Waiting;

    public long HeaderBytes => Headers.Sum(h => h.Key.Length + h.Value.Length + 4);
}

public class HttpEngine : IDisposable {
    static readonly HashSet<string> ContentHeaders = new(StringComparer.OrdinalIgnoreCase) {
        "Content-Type", "Content-Encoding", "Content-Language", "Content-Disposition",
        "Content-Location", "Content-MD5", "Content-Range", "Expires", "Last-Modified", "Allow"
    };

    const int MaxRedirects = 50;

    readonly CookieContainer cookies = new();
    HttpClient client;
    Settings settings;

    public HttpEngine(Settings settings) {
        this.settings = settings;
        client = Build(settings);
    }

    public CookieContainer Cookies => cookies;

    public void Apply(Settings next) {
        var old = client;
        settings = next;
        client = Build(next);
        old.Dispose();
    }

    HttpClient Build(Settings s) {
        var handler = new SocketsHttpHandler {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            CookieContainer = cookies,
            UseCookies = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };

        if(!s.VerifyTls) {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }

        if(s.Proxy.Trim().Length > 0) {
            handler.Proxy = new WebProxy(s.Proxy.Trim());
            handler.UseProxy = true;
        }

        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<ResponseData> Send(RequestSpec spec, IReadOnlyDictionary<string, string> vars, CancellationToken ct) {
        var ret = new ResponseData();
        HttpRequestMessage msg;
        try {
            msg = Prepare(spec, vars);
        } catch(Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException) {
            ret.Method = spec.Method;
            ret.Url = Variables.Resolve(spec.Url, vars);
            ret.Error = e.Message;

            return ret;
        }

        ret.Method = msg.Method.Method;
        ret.Url = msg.RequestUri!.ToString();
        ret.SentHeaders = CollectHeaders(msg.Headers, msg.Content?.Headers);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));

        var sw = Stopwatch.StartNew();
        try {
            using var resp = await SendFollowing(msg, AuthHeader(spec.Auth, vars)?.Key, timeout.Token);
            ret.Waiting = sw.Elapsed;
            ret.Status = (int)resp.StatusCode;
            ret.Reason = resp.ReasonPhrase ?? "";
            ret.Version = "HTTP/" + resp.Version;
            ret.Headers = CollectHeaders(resp.Headers, resp.Content.Headers);
            ret.ContentType = resp.Content.Headers.ContentType?.ToString() ?? "";
            ret.Body = await ReadBody(resp.Content, timeout.Token);
            ret.Total = sw.Elapsed;
        } catch(OperationCanceledException) {
            ret.Total = sw.Elapsed;
            ret.Error = ct.IsCancellationRequested ? "Request cancelled" : $"Timed out after {settings.TimeoutSeconds}s";
        } catch(HttpRequestException e) {
            ret.Total = sw.Elapsed;
            ret.Error = Describe(e);
        } finally {
            msg.Dispose();
        }

        return ret;
    }

    // SocketsHttpHandler drops Authorization on every redirect, even within the same site, so redirects are followed here
    async Task<HttpResponseMessage> SendFollowing(HttpRequestMessage msg, string? authHeader, CancellationToken ct) {
        var resp = await client.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
        for(int n = 0; settings.FollowRedirects && n < MaxRedirects; n++) {
            var next = Redirects.Next(msg, resp, authHeader);
            if(next == null) {
                break;
            }

            resp.Dispose();
            msg = next;
            resp = await client.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        return resp;
    }

    // A body that isn't really gzip or deflate throws InvalidDataException, and one that isn't really brotli InvalidOperationException
    static async Task<byte[]> ReadBody(HttpContent content, CancellationToken ct) {
        try {
            return await content.ReadAsByteArrayAsync(ct);
        } catch(Exception e) when (e is InvalidDataException or InvalidOperationException) {
            throw new HttpRequestException("The response says it's compressed, but its body couldn't be decompressed");
        }
    }

    static string Describe(Exception e) {
        var parts = new List<string>();
        for(Exception? cur = e; cur != null; cur = cur.InnerException) {
            if(!parts.Contains(cur.Message)) {
                parts.Add(cur.Message);
            }
        }

        return string.Join(" → ", parts);
    }

    public HttpRequestMessage Prepare(RequestSpec spec, IReadOnlyDictionary<string, string> vars) {
        var url = Variables.Resolve(spec.Url.Trim(), vars);
        if(url.Length == 0) {
            throw new UriFormatException("Enter a URL first");
        }

        var missing = Variables.Missing(url, vars);
        if(missing.Count > 0) {
            throw new UriFormatException($"The URL uses {{{{{missing[0]}}}}}, which isn't defined. Pick an environment that sets it.");
        }

        if(!Urls.HasScheme(url)) {
            url = "http://" + url;
        }

        url = WithQueryAuth(url, spec.Auth, vars);

        var uri = new Uri(url);
        if(uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) {
            throw new UriFormatException($"Can't send {uri.Scheme}:// URLs. Use http:// or https://");
        }

        var msg = new HttpRequestMessage(ReadMethod(spec.Method), uri);
        msg.Content = BuildContent(spec.Body, vars);

        foreach(var h in spec.Headers.Where(h => h.Enabled && h.Key.Trim().Length > 0)) {
            AddHeader(msg, Variables.Resolve(h.Key.Trim(), vars), Variables.Resolve(h.Value, vars));
        }

        ApplyAuth(msg, spec.Auth, vars);

        if(settings.SendUserAgent && !msg.Headers.Contains("User-Agent")) {
            msg.Headers.TryAddWithoutValidation("User-Agent", "Bellow/" + Version);
        }

        if(!msg.Headers.Contains("Accept")) {
            msg.Headers.TryAddWithoutValidation("Accept", "*/*");
        }

        return msg;
    }

    static HttpMethod ReadMethod(string text) {
        var name = text.Trim().ToUpperInvariant();
        try {
            return new HttpMethod(name);
        } catch(Exception e) when (e is FormatException or ArgumentException) {
            throw new FormatException($"Can't send a request with the method \"{name}\". Pick one like GET or POST.");
        }
    }

    public static string Version => typeof(HttpEngine).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    static void AddHeader(HttpRequestMessage msg, string key, string value) {
        if(!ContentHeaders.Contains(key)) {
            msg.Headers.TryAddWithoutValidation(key, value);
            return;
        }

        msg.Content ??= new ByteArrayContent([]);
        if(msg.Content is MultipartContent && key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) {
            value = WithBoundary(value, msg.Content.Headers.ContentType);
        }

        msg.Content.Headers.Remove(key);
        msg.Content.Headers.TryAddWithoutValidation(key, value);
    }

    static string WithBoundary(string value, MediaTypeHeaderValue? current) {
        var boundary = current?.Parameters.FirstOrDefault(p => p.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase))?.Value;
        var parts = value.Split(';').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if(boundary == null || parts.Count == 0 || !parts[0].StartsWith("multipart/", StringComparison.OrdinalIgnoreCase)) {
            return value;
        }

        parts.RemoveAll(p => p.StartsWith("boundary=", StringComparison.OrdinalIgnoreCase));
        parts.Add("boundary=" + boundary);

        return string.Join("; ", parts);
    }

    static void ApplyAuth(HttpRequestMessage msg, AuthSpec auth, IReadOnlyDictionary<string, string> vars) {
        var h = AuthHeader(auth, vars);
        if(h == null) {
            return;
        }

        msg.Headers.Remove(h.Key);
        msg.Headers.TryAddWithoutValidation(h.Key, h.Value);
    }

    public static KeyValue? AuthHeader(AuthSpec auth, IReadOnlyDictionary<string, string> vars) {
        if(auth.Kind == AuthKind.Bearer) {
            return new KeyValue("Authorization", "Bearer " + Variables.Resolve(auth.Token, vars));
        }

        if(auth.Kind == AuthKind.Basic) {
            var raw = Variables.Resolve(auth.Username, vars) + ":" + Variables.Resolve(auth.Password, vars);
            return new KeyValue("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)));
        }

        if(auth.Kind == AuthKind.ApiKey && auth.KeyPlace == ApiKeyPlace.Header && auth.KeyName.Length > 0) {
            return new KeyValue(Variables.Resolve(auth.KeyName, vars), Variables.Resolve(auth.KeyValue, vars));
        }

        return null;
    }

    public static string WithQueryAuth(string url, AuthSpec auth, IReadOnlyDictionary<string, string> vars) {
        if(auth.Kind != AuthKind.ApiKey || auth.KeyPlace != ApiKeyPlace.Query || auth.KeyName.Length == 0) {
            return url;
        }

        var pars = QueryString.Parse(url);
        pars.Add(new KeyValue(Variables.Resolve(auth.KeyName, vars), Variables.Resolve(auth.KeyValue, vars)));

        return QueryString.Build(url, pars);
    }

    static HttpContent? BuildContent(BodySpec body, IReadOnlyDictionary<string, string> vars) {
        switch(body.Kind) {
            case BodyKind.Json:
            case BodyKind.Xml:
            case BodyKind.Text:
                return TextContent(Variables.Resolve(body.Text, vars), Mime.ForBody(body.Kind)!);
            case BodyKind.GraphQL:
                return TextContent(GraphQl.Payload(body, vars), Mime.ForBody(body.Kind)!);
            case BodyKind.Form:
                return new FormUrlEncodedContent(ActiveFields(body, vars).Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));
            case BodyKind.Multipart:
                return BuildMultipart(body, vars);
        }

        return null;
    }

    static HttpContent TextContent(string text, string type) {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = new MediaTypeHeaderValue(type) { CharSet = "utf-8" };

        return content;
    }

    static IEnumerable<KeyValue> ActiveFields(BodySpec body, IReadOnlyDictionary<string, string> vars) {
        return body.Fields
            .Where(f => f.Enabled && f.Key.Length > 0)
            .Select(f => new KeyValue(Variables.Resolve(f.Key, vars), Variables.Resolve(f.Value, vars)) { IsFile = f.IsFile });
    }

    static MultipartFormDataContent BuildMultipart(BodySpec body, IReadOnlyDictionary<string, string> vars) {
        var form = new MultipartFormDataContent();
        foreach(var f in ActiveFields(body, vars)) {
            if(!f.IsFile) {
                form.Add(new StringContent(f.Value), f.Key);
                continue;
            }

            var path = Paths.Expand(f.Value);
            if(Directory.Exists(path)) {
                throw new IOException($"Can't upload {path} because it's a folder. Pick a file instead.");
            }

            var file = new ByteArrayContent(File.ReadAllBytes(path));
            file.Headers.ContentType = new MediaTypeHeaderValue(Mime.Guess(path));
            form.Add(file, f.Key, Path.GetFileName(path));
        }

        return form;
    }

    static List<KeyValue> CollectHeaders(HttpHeaders main, HttpHeaders? extra) {
        var ret = new List<KeyValue>();
        foreach(var h in main.NonValidated) {
            ret.AddRange(h.Value.Select(v => new KeyValue(h.Key, v)));
        }

        if(extra == null) {
            return ret;
        }

        foreach(var h in extra.NonValidated) {
            ret.AddRange(h.Value.Select(v => new KeyValue(h.Key, v)));
        }

        return ret;
    }

    public void Dispose() {
        client.Dispose();
        GC.SuppressFinalize(this);
    }
}
