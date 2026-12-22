using System.Text;

namespace Bellow.Core;

public enum CodeLang { Curl, Python, JavaScript, Go, CSharp, Http }

public class FlatRequest {
    public string Method { get; set; } = "GET";
    public string Url { get; set; } = "";
    public List<KeyValue> Headers { get; set; } = [];
    public BodyKind Kind { get; set; }
    public string Text { get; set; } = "";
    public List<KeyValue> Fields { get; set; } = [];

    public bool HasText => Kind is BodyKind.Json or BodyKind.Xml or BodyKind.Text;
    public bool IsForm => Kind == BodyKind.Form;
    public bool IsMultipart => Kind == BodyKind.Multipart;
}

public static class CodeGen {
    static readonly string[] Shortcuts = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    public static string Label(CodeLang lang) => lang switch {
        CodeLang.Curl => "cURL",
        CodeLang.Python => "Python",
        CodeLang.JavaScript => "JavaScript",
        CodeLang.Go => "Go",
        CodeLang.CSharp => "C#",
        _ => "HTTP file"
    };

    public static string Syntax(CodeLang lang) => lang switch {
        CodeLang.Curl => "shell",
        CodeLang.Python => "python",
        CodeLang.JavaScript => "javascript",
        CodeLang.Go => "go",
        CodeLang.CSharp => "csharp",
        _ => "http"
    };

    public static string Generate(CodeLang lang, RequestSpec spec, IReadOnlyDictionary<string, string> vars) {
        if(lang == CodeLang.Curl) {
            return Curl.Export(spec, vars);
        }

        var req = Flatten(spec, vars);

        return lang switch {
            CodeLang.Python => Python(req),
            CodeLang.JavaScript => JavaScript(req),
            CodeLang.Go => Go(req),
            CodeLang.CSharp => CSharp(req),
            _ => HttpFile(req)
        };
    }

    public static FlatRequest Flatten(RequestSpec spec, IReadOnlyDictionary<string, string> vars) {
        string R(string s) => Variables.Resolve(s, vars);

        var url = R(spec.Url.Trim());
        if(url.Length > 0 && !Urls.HasScheme(url) && Variables.Missing(url, vars).Count == 0) {
            url = "http://" + url;
        }

        var ret = new FlatRequest {
            Method = spec.Method.Trim().ToUpperInvariant(),
            Url = HttpEngine.WithQueryAuth(url, spec.Auth, vars),
            Kind = spec.Body.Kind == BodyKind.GraphQL ? BodyKind.Json : spec.Body.Kind,
            Text = BodyText(spec.Body, vars)
        };

        ret.Headers = spec.Headers
            .Where(h => h.Enabled && h.Key.Trim().Length > 0)
            .Select(h => new KeyValue(R(h.Key.Trim()), R(h.Value)))
            .ToList();
        ret.Fields = spec.Body.Fields
            .Where(f => f.Enabled && f.Key.Length > 0)
            .Select(f => new KeyValue(R(f.Key), R(f.Value)) { IsFile = f.IsFile })
            .ToList();

        var auth = HttpEngine.AuthHeader(spec.Auth, vars);
        if(auth != null) {
            ret.Headers.RemoveAll(h => h.Key.Equals(auth.Key, StringComparison.OrdinalIgnoreCase));
            ret.Headers.Add(auth);
        }

        var type = Mime.ForBody(ret.Kind);
        if(type != null && Header(ret, "Content-Type") == null) {
            ret.Headers.Add(new KeyValue("Content-Type", type));
        }

        return ret;
    }

    public static string BodyText(BodySpec body, IReadOnlyDictionary<string, string> vars) {
        if(body.Kind != BodyKind.GraphQL) {
            return Variables.Resolve(body.Text, vars);
        }

        try {
            return GraphQl.Payload(body, vars);
        } catch(System.Text.Json.JsonException) {
            return GraphQl.Payload(new BodySpec { Text = body.Text }, vars);
        }
    }

    static string? Header(FlatRequest req, string name) {
        return req.Headers.FirstOrDefault(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
    }

    static bool HasBody(FlatRequest req) => req.HasText || req.IsForm || req.IsMultipart;

    public static string Str(string s) {
        var sb = new StringBuilder("\"");
        foreach(var c in s) {
            sb.Append(c switch {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when c < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString()
            });
        }

        return sb.Append('"').ToString();
    }

    static string Indent(IEnumerable<string> lines, string pad) => string.Join("\n", lines.Select(l => pad + l));

    static string Python(FlatRequest req) {
        var sb = new StringBuilder("import requests\n\n");
        sb.Append($"url = {Str(req.Url)}\n");
        var args = new List<string> { "url" };

        if(req.Headers.Count > 0) {
            sb.Append("\nheaders = {\n").Append(Indent(req.Headers.Select(h => $"{Str(h.Key)}: {Str(h.Value)},"), "    ")).Append("\n}\n");
            args.Add("headers=headers");
        }

        if(req.HasText) {
            var multi = req.Text.Contains('\n') && !req.Text.Contains("'''") && !req.Text.Contains('\\');
            sb.Append("\npayload = ").Append(multi ? $"'''{req.Text}'''" : Str(req.Text)).Append('\n');
            args.Add("data=payload");
        }

        var text = req.Fields.Where(f => !f.IsFile || req.IsForm).ToList();
        if((req.IsForm || req.IsMultipart) && text.Count > 0) {
            sb.Append("\ndata = {\n").Append(Indent(text.Select(f => $"{Str(f.Key)}: {Str(f.Value)},"), "    ")).Append("\n}\n");
            args.Add("data=data");
        }

        var files = req.Fields.Where(f => f.IsFile && req.IsMultipart).ToList();
        if(files.Count > 0) {
            sb.Append("\nfiles = {\n").Append(Indent(files.Select(f => $"{Str(f.Key)}: open({Str(f.Value)}, \"rb\"),"), "    ")).Append("\n}\n");
            args.Add("files=files");
        }

        var call = Shortcuts.Contains(req.Method)
            ? $"requests.{req.Method.ToLowerInvariant()}({string.Join(", ", args)})"
            : $"requests.request({Str(req.Method)}, {string.Join(", ", args)})";
        sb.Append($"\nresponse = {call}\n\nprint(response.status_code)\nprint(response.text)\n");

        return sb.ToString();
    }

    static string JsLiteral(string s) {
        if(s.Contains('\n') && !s.Contains('`') && !s.Contains("${") && !s.Contains('\\')) {
            return "`" + s + "`";
        }

        return Str(s);
    }

    static string JavaScript(FlatRequest req) {
        var sb = new StringBuilder();
        var files = req.IsMultipart && req.Fields.Any(f => f.IsFile);
        if(files) {
            sb.Append("import { openAsBlob } from \"node:fs\";\n\n");
        }

        if(req.IsMultipart) {
            sb.Append("const form = new FormData();\n");
            foreach(var f in req.Fields) {
                var value = f.IsFile ? $"await openAsBlob({Str(f.Value)}), {Str(Path.GetFileName(f.Value))}" : Str(f.Value);
                sb.Append($"form.append({Str(f.Key)}, {value});\n");
            }

            sb.Append('\n');
        }

        var opts = new List<string>();
        if(req.Method != "GET") {
            opts.Add($"method: {Str(req.Method)},");
        }

        var headers = req.Headers.Where(h => !req.IsMultipart || !h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        if(headers.Count > 0) {
            opts.Add("headers: {\n" + Indent(headers.Select(h => $"{Str(h.Key)}: {Str(h.Value)},"), "    ") + "\n  },");
        }

        if(req.HasText) {
            opts.Add($"body: {JsLiteral(req.Text)},");
        }

        if(req.IsForm) {
            opts.Add("body: new URLSearchParams([\n" + Indent(req.Fields.Select(f => $"[{Str(f.Key)}, {Str(f.Value)}],"), "    ") + "\n  ]),");
        }

        if(req.IsMultipart) {
            opts.Add("body: form,");
        }

        var args = opts.Count == 0 ? Str(req.Url) : $"{Str(req.Url)}, {{\n{Indent(opts, "  ")}\n}}";
        sb.Append($"const response = await fetch({args});\n\nconsole.log(response.status);\nconsole.log(await response.text());\n");

        return sb.ToString();
    }

    static string Go(FlatRequest req) {
        var imports = new SortedSet<string> { "fmt", "io", "net/http" };
        var body = new StringBuilder();
        var headers = req.Headers;

        if(req.HasText) {
            imports.Add("strings");
            var raw = !req.Text.Contains('`');
            body.Append($"\tbody := strings.NewReader({(raw ? "`" + req.Text + "`" : Str(req.Text))})\n");
        }

        if(req.IsForm) {
            imports.Add("strings");
            imports.Add("net/url");
            body.Append("\tform := url.Values{}\n");
            body.Append(string.Concat(req.Fields.Select(f => $"\tform.Add({Str(f.Key)}, {Str(f.Value)})\n")));
            body.Append("\tbody := strings.NewReader(form.Encode())\n");
        }

        if(req.IsMultipart) {
            GoMultipart(req, imports, body);
            headers = headers.Where(h => !h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var sb = new StringBuilder("package main\n\nimport (\n");
        sb.Append(string.Concat(imports.Select(i => $"\t\"{i}\"\n"))).Append(")\n\nfunc main() {\n");
        if(body.Length > 0) {
            sb.Append(body).Append('\n');
        }

        sb.Append($"\treq, err := http.NewRequest({Str(req.Method)}, {Str(req.Url)}, {(HasBody(req) ? "body" : "nil")})\n");
        sb.Append("\tif err != nil {\n\t\tpanic(err)\n\t}\n\n");
        sb.Append(string.Concat(headers.Select(h => $"\treq.Header.Add({Str(h.Key)}, {Str(h.Value)})\n")));
        if(req.IsMultipart) {
            sb.Append("\treq.Header.Set(\"Content-Type\", w.FormDataContentType())\n");
        }

        sb.Append("\n\tres, err := http.DefaultClient.Do(req)\n\tif err != nil {\n\t\tpanic(err)\n\t}\n\tdefer res.Body.Close()\n\n");
        sb.Append("\tdata, _ := io.ReadAll(res.Body)\n\tfmt.Println(res.Status)\n\tfmt.Println(string(data))\n}\n");

        return sb.ToString();
    }

    static void GoMultipart(FlatRequest req, SortedSet<string> imports, StringBuilder body) {
        imports.Add("bytes");
        imports.Add("mime/multipart");
        body.Append("\tbody := &bytes.Buffer{}\n\tw := multipart.NewWriter(body)\n");

        foreach(var f in req.Fields.Where(f => !f.IsFile)) {
            body.Append($"\tw.WriteField({Str(f.Key)}, {Str(f.Value)})\n");
        }

        var idx = 0;
        foreach(var f in req.Fields.Where(f => f.IsFile)) {
            imports.Add("os");
            imports.Add("path/filepath");
            var n = idx == 0 ? "" : idx.ToString();
            body.Append($"\tfile{n}, err := os.Open({Str(f.Value)})\n\tif err != nil {{\n\t\tpanic(err)\n\t}}\n");
            body.Append($"\tpart{n}, _ := w.CreateFormFile({Str(f.Key)}, filepath.Base(file{n}.Name()))\n\tio.Copy(part{n}, file{n})\n\tfile{n}.Close()\n");
            idx++;
        }

        body.Append("\tw.Close()\n");
    }

    static string CSharp(FlatRequest req) {
        var usings = new SortedSet<string>();
        var sb = new StringBuilder();
        var method = Shortcuts.Contains(req.Method)
            ? "HttpMethod." + req.Method[0] + req.Method[1..].ToLowerInvariant()
            : $"new HttpMethod({Str(req.Method)})";

        sb.Append("using var client = new HttpClient();\n");
        sb.Append($"var request = new HttpRequestMessage({method}, {Str(req.Url)});\n");

        var type = Header(req, "Content-Type");
        var headers = req.Headers.Where(h => !h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        sb.Append(string.Concat(headers.Select(h => $"request.Headers.TryAddWithoutValidation({Str(h.Key)}, {Str(h.Value)});\n")));

        if(req.HasText) {
            usings.Add("System.Net.Http.Headers");
            sb.Append($"\nrequest.Content = new StringContent({CsLiteral(req.Text)});\n");
            sb.Append($"request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse({Str(type ?? "text/plain")});\n");
        }

        if(req.IsForm) {
            sb.Append("\nrequest.Content = new FormUrlEncodedContent([\n");
            sb.Append(Indent(req.Fields.Select(f => $"new({Str(f.Key)}, {Str(f.Value)}),"), "    ")).Append("\n]);\n");
        }

        if(req.IsMultipart) {
            sb.Append("\nvar form = new MultipartFormDataContent();\n");
            foreach(var f in req.Fields) {
                var line = f.IsFile
                    ? $"form.Add(new ByteArrayContent(File.ReadAllBytes({Str(f.Value)})), {Str(f.Key)}, {Str(Path.GetFileName(f.Value))});\n"
                    : $"form.Add(new StringContent({Str(f.Value)}), {Str(f.Key)});\n";
                sb.Append(line);
            }

            sb.Append("request.Content = form;\n");
        }

        sb.Append("\nvar response = await client.SendAsync(request);\n");
        sb.Append("Console.WriteLine((int)response.StatusCode);\nConsole.WriteLine(await response.Content.ReadAsStringAsync());\n");

        var head = string.Concat(usings.Select(u => $"using {u};\n"));

        return head.Length == 0 ? sb.ToString() : head + "\n" + sb;
    }

    static string CsLiteral(string s) {
        if(s.Contains('\n') && !s.Contains("\"\"\"")) {
            return "\"\"\"\n" + s + "\n\"\"\"";
        }

        return Str(s);
    }

    static string HttpFile(FlatRequest req) {
        const string boundary = "BellowBoundary";
        var sb = new StringBuilder($"{req.Method} {req.Url} HTTP/1.1\n");
        var headers = req.Headers.Where(h => !req.IsMultipart || !h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase));
        sb.Append(string.Concat(headers.Select(h => $"{h.Key}: {h.Value}\n")));

        if(req.HasText) {
            sb.Append('\n').Append(req.Text).Append('\n');
        }

        if(req.IsForm) {
            var pairs = req.Fields.Select(f => QueryString.Encode(f.Key) + "=" + QueryString.Encode(f.Value));
            sb.Append('\n').Append(string.Join("&", pairs)).Append('\n');
        }

        if(!req.IsMultipart) {
            return sb.ToString();
        }

        sb.Append($"Content-Type: multipart/form-data; boundary={boundary}\n\n");
        foreach(var f in req.Fields) {
            var file = f.IsFile ? $"; filename=\"{Path.GetFileName(f.Value)}\"" : "";
            sb.Append($"--{boundary}\nContent-Disposition: form-data; name=\"{f.Key}\"{file}\n\n");
            sb.Append(f.IsFile ? "< " + f.Value : f.Value).Append('\n');
        }

        sb.Append($"--{boundary}--\n");

        return sb.ToString();
    }
}
