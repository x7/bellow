using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bellow.Core;

public static class GraphQl {
    public static string Payload(BodySpec body, IReadOnlyDictionary<string, string> vars) {
        var obj = new JsonObject { ["query"] = Variables.Resolve(body.Text, vars) };
        var raw = Variables.Resolve(body.Variables, vars).Trim();
        if(raw.Length > 0) {
            obj["variables"] = Parse(raw);
        }

        return obj.ToJsonString();
    }

    static JsonNode? Parse(string raw) {
        try {
            return JsonNode.Parse(raw);
        } catch(JsonException e) {
            throw new JsonException("GraphQL variables aren't valid JSON. " + (Format.JsonError(raw) ?? e.Message), e);
        }
    }
}
