using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Bellow.Core;

public enum BodyFormat { Text, Json, Xml, Html, Image, Binary }

public static class Format {
    static Format() {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static BodyFormat Detect(string contentType, byte[] body) {
        var ct = contentType.ToLowerInvariant();
        if(ct.StartsWith("image/") && !ct.Contains("svg")) {
            return BodyFormat.Image;
        }

        if(ct.Contains("json")) {
            return BodyFormat.Json;
        }

        if(ct.Contains("html")) {
            return BodyFormat.Html;
        }

        if(ct.Contains("xml") || ct.Contains("svg")) {
            return BodyFormat.Xml;
        }

        return Sniff(body);
    }

    static BodyFormat Sniff(byte[] body) {
        var head = Encoding.UTF8.GetString(body, 0, Math.Min(body.Length, 512)).TrimStart();
        if(head.StartsWith('{') || head.StartsWith('[')) {
            return BodyFormat.Json;
        }

        if(head.StartsWith('<')) {
            return head.Contains("<html", StringComparison.OrdinalIgnoreCase) ? BodyFormat.Html : BodyFormat.Xml;
        }

        return LooksBinary(body) ? BodyFormat.Binary : BodyFormat.Text;
    }

    static bool LooksBinary(byte[] body) {
        var len = Math.Min(body.Length, 2048);
        for(int i = 0; i < len; i++) {
            if(body[i] == 0) {
                return true;
            }
        }

        return false;
    }

    public static string Pretty(string text, BodyFormat fmt) {
        if(fmt == BodyFormat.Json) {
            return PrettyJson(text) ?? text;
        }

        if(fmt == BodyFormat.Xml) {
            return PrettyXml(text) ?? text;
        }

        return text;
    }

    public static string? PrettyJson(string text) {
        try {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            using var ms = new MemoryStream();
            using(var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
                doc.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        } catch(JsonException) {
            return null;
        }
    }

    public static string? MinifyJson(string text) {
        try {
            using var doc = JsonDocument.Parse(text);
            using var ms = new MemoryStream();
            using(var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) {
                doc.WriteTo(writer);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        } catch(JsonException) {
            return null;
        }
    }

    public static string? JsonError(string text) {
        if(text.Trim().Length == 0 || Variables.Find(text).Any()) {
            return null;
        }

        try {
            using var doc = JsonDocument.Parse(text);

            return null;
        } catch(JsonException e) {
            return $"Line {(e.LineNumber ?? 0) + 1}: {e.Message.Split(". ")[0]}";
        }
    }

    static string? PrettyXml(string text) {
        try {
            return XDocument.Parse(text).ToString();
        } catch(XmlException) {
            return null;
        }
    }

    public static string Decode(byte[] body, string contentType) {
        var enc = Encoding.UTF8;
        var cs = contentType.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("charset=", StringComparison.OrdinalIgnoreCase));
        if(cs != null) {
            enc = TryEncoding(cs[8..].Trim('"')) ?? enc;
        }

        return enc.GetString(body);
    }

    static Encoding? TryEncoding(string name) {
        try {
            return Encoding.GetEncoding(name);
        } catch(ArgumentException) {
            return null;
        }
    }

    public static string HexDump(byte[] data, int max = 64 * 1024) {
        var buf = new StringBuilder();
        var len = Math.Min(data.Length, max);
        for(int pos = 0; pos < len; pos += 16) {
            var row = data.AsSpan(pos, Math.Min(16, len - pos));
            buf.Append(pos.ToString("x8")).Append("  ");
            buf.Append(string.Join(' ', row.ToArray().Select(b => b.ToString("x2"))).PadRight(48)).Append("  ");
            buf.Append(new string(row.ToArray().Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray()));
            buf.Append('\n');
        }

        if(data.Length > max) {
            buf.Append($"… {Units.Bytes(data.Length - max)} more");
        }

        return buf.ToString();
    }
}
