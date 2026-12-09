using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bellow.Core;

public static class JsonQuery {
    public static (string? Result, string? Error) Run(string json, string path) {
        List<string> segs;
        try {
            segs = Parse(path);
        } catch(FormatException e) {
            return (null, e.Message);
        }

        JsonNode? root;
        try {
            root = JsonNode.Parse(json);
        } catch(JsonException) {
            return (null, "The response isn't valid JSON");
        }

        var cur = new List<JsonNode?> { root };
        foreach(var seg in segs) {
            cur = cur.SelectMany(n => Step(n, seg)).ToList();
        }

        if(cur.Count == 0) {
            return (null, "Nothing matches");
        }

        var many = segs.Contains("*");
        var ret = many ? new JsonArray(cur.Select(n => n?.DeepClone()).ToArray()) : cur[0];

        return (Format.PrettyJson(ret?.ToJsonString() ?? "null") ?? "null", null);
    }

    static IEnumerable<JsonNode?> Step(JsonNode? node, string seg) {
        if(seg == "*") {
            return Children(node);
        }

        if(node is JsonArray arr && int.TryParse(seg, out var idx)) {
            idx = idx < 0 ? idx + arr.Count : idx;
            return idx >= 0 && idx < arr.Count ? [arr[idx]] : [];
        }

        if(node is JsonObject obj && obj.TryGetPropertyValue(seg, out var v)) {
            return [v];
        }

        return [];
    }

    static IEnumerable<JsonNode?> Children(JsonNode? node) {
        if(node is JsonArray arr) {
            return arr;
        }

        if(node is JsonObject obj) {
            return obj.Select(kv => kv.Value);
        }

        return [];
    }

    public static List<string> Parse(string path) {
        var p = path.Trim();
        if(p.StartsWith('$')) {
            p = p[1..];
        }

        var ret = new List<string>();
        var pos = 0;
        while(pos < p.Length) {
            pos = p[pos] switch {
                '.' => pos + 1,
                '[' => ReadBracket(p, pos, ret),
                _ => ReadName(p, pos, ret)
            };
        }

        return ret;
    }

    static int ReadBracket(string p, int pos, List<string> ret) {
        var end = p.IndexOf(']', pos);
        if(end < 0) {
            throw new FormatException("Missing ]");
        }

        ret.Add(p[(pos + 1)..end].Trim().Trim('"', '\''));

        return end + 1;
    }

    static int ReadName(string p, int pos, List<string> ret) {
        var stop = p.IndexOfAny(['.', '['], pos);
        if(stop < 0) {
            stop = p.Length;
        }

        ret.Add(p[pos..stop].Trim());

        return stop;
    }
}
