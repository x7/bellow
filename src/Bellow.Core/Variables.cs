using System.Text;
using System.Text.RegularExpressions;

namespace Bellow.Core;

public static partial class Variables {
    [GeneratedRegex(@"\{\{\s*([^{}\s]+)\s*\}\}")]
    private static partial Regex Pattern();

    public static string Resolve(string text, IReadOnlyDictionary<string, string> vars) {
        if(string.IsNullOrEmpty(text) || !text.Contains("{{")) {
            return text;
        }

        return Pattern().Replace(text, m => Lookup(m.Groups[1].Value, vars) ?? m.Value);
    }

    public static List<string> Missing(string text, IReadOnlyDictionary<string, string> vars) {
        var ret = new List<string>();
        if(string.IsNullOrEmpty(text)) {
            return ret;
        }

        foreach(Match m in Pattern().Matches(text)) {
            var name = m.Groups[1].Value;
            if(Lookup(name, vars) == null && !ret.Contains(name)) {
                ret.Add(name);
            }
        }

        return ret;
    }

    public static IEnumerable<(int Start, int Length, string Name)> Find(string text) {
        foreach(Match m in Pattern().Matches(text)) {
            yield return (m.Index, m.Length, m.Groups[1].Value);
        }
    }

    public static Dictionary<string, string> FromEnvironment(EnvironmentSpec? env) {
        var dict = new Dictionary<string, string>();
        if(env == null) {
            return dict;
        }

        foreach(var v in env.Variables.Where(v => v.Enabled && v.Key.Length > 0)) {
            dict[v.Key] = v.Value;
        }

        return dict;
    }

    static string? Lookup(string name, IReadOnlyDictionary<string, string> vars) {
        if(name.StartsWith('$')) {
            return Dynamic(name);
        }

        return vars.TryGetValue(name, out var val) ? val : null;
    }

    static string? Dynamic(string name) {
        return name switch {
            "$guid" or "$uuid" => Guid.NewGuid().ToString(),
            "$timestamp" => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            "$isoTimestamp" => DateTime.UtcNow.ToString("o"),
            "$randomInt" => Random.Shared.Next(0, 1000).ToString(),
            "$randomHex" => RandomHex(16),
            _ => null
        };
    }

    static string RandomHex(int len) {
        var buf = new StringBuilder(len);
        for(int i = 0; i < len; i++) {
            buf.Append("0123456789abcdef"[Random.Shared.Next(16)]);
        }

        return buf.ToString();
    }
}
