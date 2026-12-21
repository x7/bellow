namespace Bellow.Core;

public static class Paths {
    public static string Expand(string path) {
        path = path.Trim();
        if(path.StartsWith("~/")) {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        }

        return path;
    }

    public static string SafeName(string name) {
        var bad = Path.GetInvalidFileNameChars();
        var ret = new string(name.Trim().Select(c => bad.Contains(c) || c == '/' || c == '\\' ? '-' : c).ToArray());

        return ret.Length == 0 ? "Untitled" : ret;
    }
}

public static class Urls {
    public static bool HasScheme(string url) {
        var sep = url.IndexOf("://", StringComparison.Ordinal);
        if(sep <= 0 || !char.IsAsciiLetter(url[0])) {
            return false;
        }

        return url[..sep].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.');
    }
}

public static class Mime {
    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase) {
        [".json"] = "application/json",
        [".xml"] = "application/xml",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".html"] = "text/html",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml",
        [".pdf"] = "application/pdf",
        [".zip"] = "application/zip"
    };

    public static string? ForBody(BodyKind kind) {
        return kind switch {
            BodyKind.Json or BodyKind.GraphQL => "application/json",
            BodyKind.Xml => "application/xml",
            BodyKind.Text => "text/plain",
            BodyKind.Form => "application/x-www-form-urlencoded",
            _ => null
        };
    }

    public static string Guess(string path) {
        return Types.TryGetValue(Path.GetExtension(path), out var t) ? t : "application/octet-stream";
    }

    public static string Extension(string contentType) {
        var ct = contentType.Split(';')[0].Trim();
        var hit = Types.FirstOrDefault(kv => kv.Value.Equals(ct, StringComparison.OrdinalIgnoreCase));

        return hit.Key ?? ".bin";
    }
}

public static class Units {
    public static string Bytes(long n) {
        if(n < 1024) {
            return n + " B";
        }

        if(n < 1024 * 1024) {
            return (n / 1024.0).ToString("0.#") + " KB";
        }

        return (n / 1024.0 / 1024.0).ToString("0.##") + " MB";
    }

    public static string Millis(TimeSpan t) {
        if(t.TotalMilliseconds < 1000) {
            return Math.Round(t.TotalMilliseconds) + " ms";
        }

        return t.TotalSeconds.ToString("0.00") + " s";
    }
}
