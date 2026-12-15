using System.Text;

namespace Bellow.Core;

public static class QueryString {
    public static (string Base, string Query, string Fragment) Split(string url) {
        var frag = "";
        var hashPos = url.IndexOf('#');
        if(hashPos >= 0) {
            frag = url[hashPos..];
            url = url[..hashPos];
        }

        var q = url.IndexOf('?');
        if(q < 0) {
            return (url, "", frag);
        }

        return (url[..q], url[(q + 1)..], frag);
    }

    public static List<KeyValue> Parse(string url) {
        var query = Split(url).Query;
        var ret = new List<KeyValue>();
        if(query.Length == 0) {
            return ret;
        }

        foreach(var part in query.Split('&')) {
            if(part.Length == 0) {
                continue;
            }

            var eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            var val = eq < 0 ? "" : part[(eq + 1)..];
            ret.Add(new KeyValue(Decode(key), Decode(val)));
        }

        return ret;
    }

    public static string Build(string url, IEnumerable<KeyValue> pars) {
        var (baseUrl, _, frag) = Split(url);
        var parts = pars
            .Where(p => p.Enabled && (p.Key.Length > 0 || p.Value.Length > 0))
            .Select(p => p.Value.Length == 0 ? Encode(p.Key) : Encode(p.Key) + "=" + Encode(p.Value))
            .ToList();

        if(parts.Count == 0) {
            return baseUrl + frag;
        }

        return baseUrl + "?" + string.Join("&", parts) + frag;
    }

    public static string Encode(string s) {
        var buf = new StringBuilder();
        var pos = 0;
        foreach(var (start, len, _) in Variables.Find(s)) {
            buf.Append(Escape(s[pos..start]));
            buf.Append(s, start, len);
            pos = start + len;
        }

        buf.Append(Escape(s[pos..]));

        return buf.ToString();
    }

    static string Escape(string s) => Uri.EscapeDataString(s).Replace("%24", "$");

    public static string Decode(string s) {
        try {
            return Uri.UnescapeDataString(s.Replace('+', ' '));
        } catch(UriFormatException) {
            return s;
        }
    }
}
