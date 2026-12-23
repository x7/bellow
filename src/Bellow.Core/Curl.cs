using System.Text;

namespace Bellow.Core;

public static class Curl {
    const string ShortWithValue = "AbCcDdEeFHKmoPQrTtUuwXxYyz";

    static readonly HashSet<string> ValueFlags = [
        "-o", "--output", "-m", "--max-time", "--connect-timeout", "-w", "--write-out",
        "--retry", "-x", "--proxy", "--cacert", "-E", "--cert", "--key", "-c", "--cookie-jar", "-T", "--upload-file",
        "-C", "--continue-at", "-D", "--dump-header", "-K", "--config", "-P", "--ftp-port", "-Q", "--quote",
        "-r", "--range", "-t", "--telnet-option", "-U", "--proxy-user", "-Y", "--speed-limit", "-y", "--speed-time",
        "-z", "--time-cond", "--resolve", "--max-redirs"
    ];

    public static bool LooksLikeCurl(string text) {
        return text.TrimStart().StartsWith("curl ", StringComparison.OrdinalIgnoreCase);
    }

    public static RequestSpec Parse(string command) {
        var args = Tokenize(command);
        if(args.Count > 0 && args[0].Equals("curl", StringComparison.OrdinalIgnoreCase)) {
            args.RemoveAt(0);
        }

        var spec = new RequestSpec { Method = "" };
        var data = new List<string>();
        var state = new ParseState();

        for(int i = 0; i < args.Count; i++) {
            i = ParseArg(args, i, spec, data, state);
        }

        FinishBody(spec, data, state);
        if(spec.Method.Length == 0) {
            spec.Method = (data.Count > 0 && !state.Get) || spec.Body.Kind != BodyKind.None ? "POST" : "GET";
        }

        spec.Name = NameFromUrl(spec.Url);

        return spec;
    }

    class ParseState {
        public bool Get;
        public bool Json;
    }

    static int ParseArg(List<string> args, int i, RequestSpec spec, List<string> data, ParseState state) {
        SplitShort(args, i);
        var arg = args[i];
        var next = i + 1 < args.Count ? args[i + 1] : "";

        switch(arg) {
            case "-X":
            case "--request":
                spec.Method = next.ToUpperInvariant();
                return i + 1;
            case "-H":
            case "--header":
                AddHeader(spec, next);
                return i + 1;
            case "-d":
            case "--data":
            case "--data-raw":
            case "--data-binary":
            case "--data-ascii":
                data.Add(next);
                return i + 1;
            case "--data-urlencode":
                data.Add(EncodePair(next));
                return i + 1;
            case "--json":
                data.Add(next);
                state.Json = true;

                return i + 1;
            case "-F":
            case "--form":
            case "--form-string":
                AddFormField(spec, next, arg != "--form-string");
                return i + 1;
            case "-u":
            case "--user":
                SetBasic(spec, next);
                return i + 1;
            case "-A":
            case "--user-agent":
                spec.Headers.Add(new KeyValue("User-Agent", next));
                return i + 1;
            case "-b":
            case "--cookie":
                spec.Headers.Add(new KeyValue("Cookie", next));
                return i + 1;
            case "-e":
            case "--referer":
                spec.Headers.Add(new KeyValue("Referer", next));
                return i + 1;
            case "--url":
                spec.Url = next;
                return i + 1;
            case "-G":
            case "--get":
                state.Get = true;
                return i;
            case "-I":
            case "--head":
                spec.Method = "HEAD";
                return i;
        }

        if(ValueFlags.Contains(arg)) {
            return i + 1;
        }

        if(!arg.StartsWith('-') && spec.Url.Length == 0) {
            spec.Url = arg;
        }

        return i;
    }

    static void SplitShort(List<string> args, int i) {
        var arg = args[i];
        if(arg.Length < 3 || arg[0] != '-' || arg[1] == '-') {
            return;
        }

        var rest = arg[2..];
        args[i] = arg[..2];
        args.Insert(i + 1, ShortWithValue.Contains(arg[1]) ? rest : "-" + rest);
    }

    static void AddHeader(RequestSpec spec, string raw) {
        var colon = raw.IndexOf(':');
        if(colon <= 0) {
            return;
        }

        spec.Headers.Add(new KeyValue(raw[..colon].Trim(), raw[(colon + 1)..].Trim()));
    }

    static void AddFormField(RequestSpec spec, string raw, bool allowFile) {
        var eq = raw.IndexOf('=');
        if(eq <= 0) {
            return;
        }

        var val = raw[(eq + 1)..];
        var isFile = allowFile && val.StartsWith('@');
        if(isFile) {
            val = val[1..].Split(';')[0];
        }

        spec.Body.Kind = BodyKind.Multipart;
        spec.Body.Fields.Add(new KeyValue(raw[..eq], val) { IsFile = isFile });
    }

    static void SetBasic(RequestSpec spec, string raw) {
        var colon = raw.IndexOf(':');
        spec.Auth.Kind = AuthKind.Basic;
        spec.Auth.Username = colon < 0 ? raw : raw[..colon];
        spec.Auth.Password = colon < 0 ? "" : raw[(colon + 1)..];
    }

    static string EncodePair(string raw) {
        var eq = raw.IndexOf('=');
        if(eq < 0) {
            return QueryString.Encode(raw);
        }

        return raw[..(eq + 1)] + QueryString.Encode(raw[(eq + 1)..]);
    }

    static void FinishBody(RequestSpec spec, List<string> data, ParseState state) {
        if(data.Count == 0) {
            return;
        }

        var joined = string.Join("&", data);
        if(state.Get) {
            spec.Url += (spec.Url.Contains('?') ? "&" : "?") + joined;
            return;
        }

        if(state.Json) {
            AddDefault(spec, "Content-Type", "application/json");
            AddDefault(spec, "Accept", "application/json");
        }

        var type = spec.Headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        spec.Body.Kind = PickKind(type, joined);
        spec.Body.Text = joined;

        if(spec.Body.Kind == BodyKind.Form) {
            spec.Body.Fields = QueryString.Parse("?" + joined);
            spec.Body.Text = "";
        }

        if(IsDefaultType(spec.Body.Kind, type)) {
            spec.Headers.RemoveAll(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));
        }
    }

    static BodyKind PickKind(string type, string body) {
        if(type.Contains("json")) {
            return BodyKind.Json;
        }

        if(type.Contains("xml")) {
            return BodyKind.Xml;
        }

        if(type.Length > 0 && !type.Contains("x-www-form-urlencoded")) {
            return BodyKind.Text;
        }

        var trimmed = body.TrimStart();
        if(type.Length == 0 && (trimmed.StartsWith('{') || trimmed.StartsWith('['))) {
            return BodyKind.Json;
        }

        return body.Contains('=') ? BodyKind.Form : BodyKind.Text;
    }

    static bool IsDefaultType(BodyKind kind, string type) {
        var t = type.Split(';')[0].Trim().ToLowerInvariant();

        return t == Mime.ForBody(kind);
    }

    static void AddDefault(RequestSpec spec, string key, string value) {
        if(spec.Headers.Any(h => h.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) {
            return;
        }

        spec.Headers.Add(new KeyValue(key, value));
    }

    public static string NameFromUrl(string url) {
        var (baseUrl, _, _) = QueryString.Split(url);
        var noScheme = baseUrl.Contains("://") ? baseUrl[(baseUrl.IndexOf("://") + 3)..] : baseUrl;
        var slash = noScheme.IndexOf('/');
        var path = slash < 0 ? "" : noScheme[slash..].TrimEnd('/');
        if(path.Length == 0) {
            return noScheme.Length > 0 ? noScheme : "Untitled";
        }

        return path;
    }

    public static List<string> Tokenize(string cmd) {
        var ret = new List<string>();
        var cur = new StringBuilder();
        var inToken = false;
        var i = 0;

        while(i < cmd.Length) {
            var c = cmd[i];
            if(c == '\\' && i + 1 < cmd.Length && (cmd[i + 1] == '\n' || cmd[i + 1] == '\r')) {
                i = SkipNewline(cmd, i + 1);
                continue;
            }

            if(char.IsWhiteSpace(c)) {
                Flush(ret, cur, ref inToken);
                i++;
                continue;
            }

            inToken = true;
            i = ReadPiece(cmd, i, cur);
        }

        Flush(ret, cur, ref inToken);

        return ret;
    }

    static int SkipNewline(string cmd, int i) {
        if(cmd[i] == '\r' && i + 1 < cmd.Length && cmd[i + 1] == '\n') {
            return i + 2;
        }

        return i + 1;
    }

    static void Flush(List<string> ret, StringBuilder cur, ref bool inToken) {
        if(inToken) {
            ret.Add(cur.ToString());
        }

        cur.Clear();
        inToken = false;
    }

    static int ReadPiece(string cmd, int i, StringBuilder cur) {
        var c = cmd[i];
        if(c == '$' && i + 1 < cmd.Length && cmd[i + 1] == '\'') {
            return ReadAnsi(cmd, i + 2, cur);
        }

        if(c == '\'') {
            var end = cmd.IndexOf('\'', i + 1);
            end = end < 0 ? cmd.Length : end;
            cur.Append(cmd, i + 1, end - i - 1);

            return end + 1;
        }

        if(c == '"') {
            return ReadDouble(cmd, i + 1, cur);
        }

        if(c == '\\' && i + 1 < cmd.Length) {
            cur.Append(cmd[i + 1]);
            return i + 2;
        }

        cur.Append(c);

        return i + 1;
    }

    static int ReadDouble(string cmd, int i, StringBuilder cur) {
        while(i < cmd.Length && cmd[i] != '"') {
            var escaped = cmd[i] == '\\' && i + 1 < cmd.Length && "\"\\$`\n".Contains(cmd[i + 1]);
            if(escaped) {
                i++;
            }

            cur.Append(cmd[i]);
            i++;
        }

        return i + 1;
    }

    static int ReadAnsi(string cmd, int i, StringBuilder cur) {
        while(i < cmd.Length && cmd[i] != '\'') {
            if(cmd[i] != '\\' || i + 1 >= cmd.Length) {
                cur.Append(cmd[i]);
                i++;
                continue;
            }

            i = ReadAnsiEscape(cmd, i + 1, cur);
        }

        return i + 1;
    }

    static int ReadAnsiEscape(string cmd, int i, StringBuilder cur) {
        var e = cmd[i];
        var simple = e switch {
            'n' => "\n",
            't' => "\t",
            'r' => "\r",
            '\\' => "\\",
            '\'' => "'",
            '"' => "\"",
            _ => null
        };

        if(simple != null) {
            cur.Append(simple);
            return i + 1;
        }

        if((e == 'u' || e == 'x') && i + 1 < cmd.Length) {
            var len = e == 'u' ? 4 : 2;
            var hex = new string(cmd.Skip(i + 1).Take(len).TakeWhile(Uri.IsHexDigit).ToArray());
            if(hex.Length > 0) {
                cur.Append((char)Convert.ToInt32(hex, 16));
                return i + 1 + hex.Length;
            }
        }

        cur.Append('\\').Append(e);

        return i + 1;
    }

    public static string Export(RequestSpec spec, IReadOnlyDictionary<string, string> vars) {
        string R(string s) => Variables.Resolve(s, vars);

        var lines = new List<string>();
        var method = spec.Method.ToUpperInvariant();
        var url = HttpEngine.WithQueryAuth(R(spec.Url), spec.Auth, vars);
        var hasBody = spec.Body.Kind != BodyKind.None;
        lines.Add(method == "GET" && !hasBody ? $"curl {Quote(url)}" : $"curl -X {method} {Quote(url)}");

        var authKey = HttpEngine.AuthHeader(spec.Auth, vars)?.Key;
        var headers = spec.Headers
            .Where(h => h.Enabled && h.Key.Trim().Length > 0)
            .Select(h => new KeyValue(R(h.Key.Trim()), R(h.Value)))
            .Where(h => !SameName(h.Key, authKey))
            .ToList();
        foreach(var h in headers) {
            lines.Add($"-H {Quote(h.Key + ": " + h.Value)}");
        }

        var hasType = headers.Any(h => SameName(h.Key, "Content-Type"));
        lines.AddRange(AuthLines(spec.Auth, R));
        lines.AddRange(BodyLines(spec.Body, CodeGen.BodyText(spec.Body, vars), R, hasType));

        return string.Join(" \\\n  ", lines);
    }

    static bool SameName(string key, string? other) {
        return key.Equals(other, StringComparison.OrdinalIgnoreCase);
    }

    static IEnumerable<string> AuthLines(AuthSpec auth, Func<string, string> r) {
        if(auth.Kind == AuthKind.Bearer) {
            yield return $"-H {Quote("Authorization: Bearer " + r(auth.Token))}";
        }

        if(auth.Kind == AuthKind.Basic) {
            yield return $"-u {Quote(r(auth.Username) + ":" + r(auth.Password))}";
        }

        if(auth.Kind == AuthKind.ApiKey && auth.KeyPlace == ApiKeyPlace.Header && auth.KeyName.Length > 0) {
            yield return $"-H {Quote(r(auth.KeyName) + ": " + r(auth.KeyValue))}";
        }
    }

    static IEnumerable<string> BodyLines(BodySpec body, string text, Func<string, string> r, bool hasType) {
        var fields = body.Fields.Where(f => f.Enabled && f.Key.Length > 0).ToList();
        if(body.Kind == BodyKind.Form) {
            return fields.Select(f => $"--data-urlencode {Quote(r(f.Key) + "=" + r(f.Value))}");
        }

        if(body.Kind == BodyKind.Multipart) {
            return fields.Select(f => $"-F {Quote(r(f.Key) + "=" + (f.IsFile ? "@" : "") + r(f.Value))}");
        }

        var type = Mime.ForBody(body.Kind);
        if(type == null) {
            return [];
        }

        var data = $"--data-raw {Quote(text)}";
        if(hasType) {
            return [data];
        }

        return [$"-H {Quote("Content-Type: " + type)}", data];
    }

    public static string Quote(string s) {
        return "'" + s.Replace("'", "'\\''") + "'";
    }
}
