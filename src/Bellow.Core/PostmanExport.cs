using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bellow.Core;

public static class PostmanExport {
    const string Schema = "https://schema.getpostman.com/json/collection/v2.1.0/collection.json";

    public static string Collection(TreeNode folder) {
        var root = new JsonObject {
            ["info"] = new JsonObject {
                ["_postman_id"] = Guid.NewGuid().ToString(),
                ["name"] = folder.Name,
                ["schema"] = Schema
            },
            ["item"] = Items(folder)
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static string Environment(EnvironmentSpec env) {
        var root = new JsonObject {
            ["id"] = Guid.NewGuid().ToString(),
            ["name"] = env.Name,
            ["values"] = Pairs(env.Variables, "enabled"),
            ["_postman_variable_scope"] = "environment"
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static int Skipped(TreeNode folder) {
        return folder.Children.Sum(c => c.IsFolder ? Skipped(c) : c.Request?.Kind == RequestKind.WebSocket ? 1 : 0);
    }

    static JsonArray Items(TreeNode folder) {
        var ret = new JsonArray();
        foreach(var c in folder.Children) {
            if(c.IsFolder) {
                ret.Add((JsonNode)new JsonObject { ["name"] = c.Name, ["item"] = Items(c) });
                continue;
            }

            if(c.Request == null || c.Request.Kind == RequestKind.WebSocket) {
                continue;
            }

            ret.Add((JsonNode)new JsonObject { ["name"] = c.Name, ["request"] = Request(c.Request) });
        }

        return ret;
    }

    static JsonObject Request(RequestSpec spec) {
        var ret = new JsonObject {
            ["method"] = spec.Method.ToUpperInvariant(),
            ["header"] = Pairs(spec.Headers, "disabled"),
            ["url"] = spec.Url
        };

        var body = Body(spec.Body);
        if(body != null) {
            ret["body"] = body;
        }

        var auth = Auth(spec.Auth);
        if(auth != null) {
            ret["auth"] = auth;
        }

        if(spec.Notes.Length > 0) {
            ret["description"] = spec.Notes;
        }

        return ret;
    }

    static JsonObject? Body(BodySpec body) {
        return body.Kind switch {
            BodyKind.Json => Raw(body.Text, "json"),
            BodyKind.Xml => Raw(body.Text, "xml"),
            BodyKind.Text => Raw(body.Text, "text"),
            BodyKind.Form => new JsonObject { ["mode"] = "urlencoded", ["urlencoded"] = Pairs(body.Fields, "disabled") },
            BodyKind.Multipart => new JsonObject { ["mode"] = "formdata", ["formdata"] = FormData(body.Fields) },
            BodyKind.GraphQL => new JsonObject {
                ["mode"] = "graphql",
                ["graphql"] = new JsonObject { ["query"] = body.Text, ["variables"] = body.Variables }
            },
            _ => null
        };
    }

    static JsonObject Raw(string text, string lang) {
        return new JsonObject {
            ["mode"] = "raw",
            ["raw"] = text,
            ["options"] = new JsonObject { ["raw"] = new JsonObject { ["language"] = lang } }
        };
    }

    static JsonArray FormData(List<KeyValue> fields) {
        var ret = new JsonArray();
        foreach(var f in fields) {
            var item = new JsonObject { ["key"] = f.Key, ["type"] = f.IsFile ? "file" : "text" };
            item[f.IsFile ? "src" : "value"] = f.Value;
            if(!f.Enabled) {
                item["disabled"] = true;
            }

            ret.Add((JsonNode)item);
        }

        return ret;
    }

    static JsonObject? Auth(AuthSpec auth) {
        return auth.Kind switch {
            AuthKind.Bearer => AuthOf("bearer", ("token", auth.Token)),
            AuthKind.Basic => AuthOf("basic", ("username", auth.Username), ("password", auth.Password)),
            AuthKind.ApiKey => AuthOf("apikey", ("key", auth.KeyName), ("value", auth.KeyValue), ("in", auth.KeyPlace == ApiKeyPlace.Query ? "query" : "header")),
            _ => null
        };
    }

    static JsonObject AuthOf(string type, params (string Key, string Value)[] vals) {
        var arr = new JsonArray();
        foreach(var (k, v) in vals) {
            arr.Add((JsonNode)new JsonObject { ["key"] = k, ["value"] = v, ["type"] = "string" });
        }

        return new JsonObject { ["type"] = type, [type] = arr };
    }

    static JsonArray Pairs(List<KeyValue> items, string flag) {
        var ret = new JsonArray();
        foreach(var kv in items) {
            var item = new JsonObject { ["key"] = kv.Key, ["value"] = kv.Value };
            if(flag == "enabled") {
                item["enabled"] = kv.Enabled;
            }

            if(flag == "disabled" && !kv.Enabled) {
                item["disabled"] = true;
            }

            ret.Add((JsonNode)item);
        }

        return ret;
    }
}
