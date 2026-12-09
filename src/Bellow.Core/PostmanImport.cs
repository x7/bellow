using System.Text.Json.Nodes;

namespace Bellow.Core;

public class ImportedItem {
    public string Name { get; set; } = "";
    public RequestSpec? Request { get; set; }
    public List<ImportedItem> Children { get; set; } = [];
}

public static class PostmanImport {
    public static bool LooksLikePostman(string json) {
        return json.Contains("schema.getpostman.com") || json.Contains("\"_postman_id\"");
    }

    public static ImportedItem ParseCollection(string json) {
        var root = JsonNode.Parse(json) ?? throw new FormatException("Empty file");
        var info = root["info"];
        var ret = new ImportedItem { Name = Str(info?["name"]) ?? "Imported" };
        ret.Children = Items(root["item"]);

        return ret;
    }

    public static EnvironmentSpec ParseEnvironment(string json) {
        var root = JsonNode.Parse(json) ?? throw new FormatException("Empty file");
        var env = new EnvironmentSpec { Name = Str(root["name"]) ?? "Imported" };
        env.Variables = Pairs(root["values"]);

        return env;
    }

    static List<ImportedItem> Items(JsonNode? node) {
        var ret = new List<ImportedItem>();
        if(node is not JsonArray arr) {
            return ret;
        }

        foreach(var item in arr.OfType<JsonObject>()) {
            ret.Add(Item(item));
        }

        return ret;
    }

    static ImportedItem Item(JsonObject item) {
        var name = Str(item["name"]) ?? "Untitled";
        if(item["item"] != null) {
            return new ImportedItem { Name = name, Children = Items(item["item"]) };
        }

        return new ImportedItem { Name = name, Request = Request(item["request"], name) };
    }

    static RequestSpec Request(JsonNode? req, string name) {
        var spec = new RequestSpec { Name = name };
        if(req is JsonValue) {
            spec.Url = Str(req) ?? "";
            return spec;
        }

        if(req == null) {
            return spec;
        }

        spec.Method = (Str(req["method"]) ?? "GET").ToUpperInvariant();
        spec.Url = Url(req["url"]);
        spec.Headers = Pairs(req["header"]);
        spec.Body = Body(req["body"]);
        spec.Auth = Auth(req["auth"]);
        spec.Notes = Str(req["description"]) ?? "";

        return spec;
    }

    static string Url(JsonNode? url) {
        if(url is JsonValue) {
            return Str(url) ?? "";
        }

        return Str(url?["raw"]) ?? "";
    }

    static BodySpec Body(JsonNode? body) {
        var ret = new BodySpec();
        var mode = Str(body?["mode"]);
        if(body == null || mode == null) {
            return ret;
        }

        if(mode == "raw") {
            var lang = Str(body["options"]?["raw"]?["language"]) ?? "";
            ret.Text = Str(body["raw"]) ?? "";
            ret.Kind = lang switch {
                "json" => BodyKind.Json,
                "xml" => BodyKind.Xml,
                _ => ret.Text.TrimStart().StartsWith('{') ? BodyKind.Json : BodyKind.Text
            };

            return ret;
        }

        if(mode == "urlencoded") {
            ret.Kind = BodyKind.Form;
            ret.Fields = Pairs(body["urlencoded"]);
        }

        if(mode == "formdata") {
            ret.Kind = BodyKind.Multipart;
            ret.Fields = FormData(body["formdata"]);
        }

        if(mode == "graphql") {
            ret.Kind = BodyKind.GraphQL;
            ret.Text = Str(body["graphql"]?["query"]) ?? "";
            ret.Variables = Str(body["graphql"]?["variables"]) ?? "";
        }

        return ret;
    }

    static List<KeyValue> FormData(JsonNode? node) {
        var ret = Pairs(node);
        if(node is not JsonArray arr) {
            return ret;
        }

        for(int i = 0; i < arr.Count && i < ret.Count; i++) {
            if(Str(arr[i]?["type"]) == "file") {
                ret[i].IsFile = true;
                ret[i].Value = Str(arr[i]?["src"]) ?? "";
            }
        }

        return ret;
    }

    static AuthSpec Auth(JsonNode? auth) {
        var ret = new AuthSpec();
        var type = Str(auth?["type"]);
        if(auth == null || type == null) {
            return ret;
        }

        var vals = Pairs(auth[type]).ToDictionary(p => p.Key, p => p.Value);
        string V(string k) => vals.TryGetValue(k, out var v) ? v : "";

        switch(type) {
            case "bearer":
                ret.Kind = AuthKind.Bearer;
                ret.Token = V("token");
                break;
            case "basic":
                ret.Kind = AuthKind.Basic;
                ret.Username = V("username");
                ret.Password = V("password");
                break;
            case "apikey":
                ret.Kind = AuthKind.ApiKey;
                ret.KeyName = V("key");
                ret.KeyValue = V("value");
                ret.KeyPlace = V("in") == "query" ? ApiKeyPlace.Query : ApiKeyPlace.Header;
                break;
        }

        return ret;
    }

    static List<KeyValue> Pairs(JsonNode? node) {
        var ret = new List<KeyValue>();
        if(node is not JsonArray arr) {
            return ret;
        }

        foreach(var p in arr.OfType<JsonObject>()) {
            var disabled = p["disabled"] is JsonValue d && d.TryGetValue<bool>(out var b) && b;
            var enabled = p["enabled"] is not JsonValue e || !e.TryGetValue<bool>(out var en) || en;
            ret.Add(new KeyValue(Str(p["key"]) ?? "", Str(p["value"]) ?? "", enabled && !disabled));
        }

        return ret;
    }

    static string? Str(JsonNode? node) {
        if(node is not JsonValue v) {
            return null;
        }

        if(v.TryGetValue<string>(out var s)) {
            return s;
        }

        return v.ToJsonString();
    }
}
