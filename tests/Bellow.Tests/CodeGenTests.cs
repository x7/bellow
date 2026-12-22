using Bellow.Core;

namespace Bellow.Tests;

public class CodeGenTests {
    static readonly Dictionary<string, string> Vars = new() { ["base"] = "https://api.x.io", ["tok"] = "s3cret" };

    static RequestSpec JsonPost() => new() {
        Method = "POST",
        Url = "{{base}}/users?page=1",
        Headers = [new KeyValue("Accept", "application/json"), new KeyValue("X-Off", "1", false)],
        Body = new BodySpec { Kind = BodyKind.Json, Text = "{\n  \"name\": \"Ada\"\n}" },
        Auth = new AuthSpec { Kind = AuthKind.Bearer, Token = "{{tok}}" }
    };

    [Fact]
    public void FlattenResolvesAuthAndContentType() {
        var flat = CodeGen.Flatten(JsonPost(), Vars);

        Assert.Equal("https://api.x.io/users?page=1", flat.Url);
        Assert.Equal(["Accept", "Authorization", "Content-Type"], flat.Headers.Select(h => h.Key));
        Assert.Equal("Bearer s3cret", flat.Headers[1].Value);
        Assert.Equal("application/json", flat.Headers[2].Value);
    }

    [Theory]
    [InlineData("localhost:3000/users", "http://localhost:3000/users")]
    [InlineData("{{host}}/users", "http://localhost:3000/users")]
    [InlineData("https://api.x.io/users", "https://api.x.io/users")]
    [InlineData("{{missing}}/users", "{{missing}}/users")]
    public void FlattenAddsHttpLikeTheEngine(string url, string expected) {
        var spec = new RequestSpec { Url = url };
        var vars = new Dictionary<string, string> { ["host"] = "localhost:3000" };

        Assert.Equal(expected, CodeGen.Flatten(spec, vars).Url);
    }

    [Theory]
    [InlineData(CodeLang.Python, "requests.post(url, headers=headers, data=payload)")]
    [InlineData(CodeLang.JavaScript, "method: \"POST\",")]
    [InlineData(CodeLang.Go, "http.NewRequest(\"POST\", \"https://api.x.io/users?page=1\", body)")]
    [InlineData(CodeLang.CSharp, "new HttpRequestMessage(HttpMethod.Post, \"https://api.x.io/users?page=1\")")]
    [InlineData(CodeLang.Http, "POST https://api.x.io/users?page=1 HTTP/1.1\nAccept: application/json\nAuthorization: Bearer s3cret")]
    [InlineData(CodeLang.Curl, "curl -X POST 'https://api.x.io/users?page=1'")]
    public void GeneratesEachLanguage(CodeLang lang, string expected) {
        var code = CodeGen.Generate(lang, JsonPost(), Vars);

        Assert.Contains(expected, code);
        Assert.DoesNotContain("X-Off", code);
        Assert.Contains("Ada", code);
    }

    [Fact]
    public void GoImportsOnlyWhatItUses() {
        var get = CodeGen.Generate(CodeLang.Go, new RequestSpec { Url = "https://x.io" }, Vars);
        var form = CodeGen.Generate(CodeLang.Go, new RequestSpec {
            Method = "POST",
            Url = "https://x.io",
            Body = new BodySpec { Kind = BodyKind.Form, Fields = [new KeyValue("a", "1")] }
        }, Vars);

        Assert.DoesNotContain("\"strings\"", get);
        Assert.Contains("nil)", get);
        Assert.Contains("\"net/url\"", form);
        Assert.Contains("form.Add(\"a\", \"1\")", form);
    }

    [Fact]
    public void EscapesStrings() {
        Assert.Equal("\"a\\\"b\\\\c\\n\\u0001\"", CodeGen.Str("a\"b\\c\n\u0001"));
    }

    [Fact]
    public void GraphQlPayloadAndCurl() {
        var spec = new RequestSpec {
            Method = "POST",
            Url = "{{base}}/graphql",
            Body = new BodySpec { Kind = BodyKind.GraphQL, Text = "query { user(id: 1) { name } }", Variables = "{\"id\": \"{{tok}}\"}" }
        };

        var payload = GraphQl.Payload(spec.Body, Vars);
        var curl = Curl.Export(spec, Vars);

        Assert.Equal("{\"query\":\"query { user(id: 1) { name } }\",\"variables\":{\"id\":\"s3cret\"}}", payload);
        Assert.Contains("Content-Type: application/json", curl);
        Assert.Contains("\"variables\":{\"id\":\"s3cret\"}", curl);
        Assert.Throws<System.Text.Json.JsonException>(() => GraphQl.Payload(new BodySpec { Kind = BodyKind.GraphQL, Variables = "{nope" }, Vars));
    }

    [Fact]
    public void JsonQuerySelects() {
        var json = "{\"data\":[{\"id\":1,\"name\":\"Ada\"},{\"id\":2,\"name\":\"Linus\"}],\"total\":2}";

        Assert.Equal("2", JsonQuery.Run(json, "$.total").Result);
        Assert.Equal("\"Linus\"", JsonQuery.Run(json, "data[-1].name").Result);
        Assert.Equal("\"Ada\"", JsonQuery.Run(json, "$['data'][0]['name']").Result);
        Assert.Contains("\"Linus\"", JsonQuery.Run(json, "$.data[*].name").Result);
        Assert.Equal("Nothing matches", JsonQuery.Run(json, "$.nope").Error);
        Assert.Equal("Missing ]", JsonQuery.Run(json, "$.data[0").Error);
    }
}
