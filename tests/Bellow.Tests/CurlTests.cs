using Bellow.Core;

namespace Bellow.Tests;

public class CurlTests {
    [Fact]
    public void ParsesChromeStyleCommand() {
        var cmd = "curl 'https://api.example.com/users?page=2' \\\n  -H 'accept: application/json' \\\n  -H 'authorization: Bearer abc' \\\n  --compressed";
        var spec = Curl.Parse(cmd);

        Assert.Equal("GET", spec.Method);
        Assert.Equal("https://api.example.com/users?page=2", spec.Url);
        Assert.Equal(2, spec.Headers.Count);
        Assert.Equal("authorization", spec.Headers[1].Key);
        Assert.Equal("Bearer abc", spec.Headers[1].Value);
        Assert.Equal("/users", spec.Name);
    }

    [Fact]
    public void JsonDataBecomesJsonBodyAndPost() {
        var spec = Curl.Parse("curl -H \"Content-Type: application/json\" -d '{\"a\": 1}' https://x.io/items");

        Assert.Equal("POST", spec.Method);
        Assert.Equal(BodyKind.Json, spec.Body.Kind);
        Assert.Equal("{\"a\": 1}", spec.Body.Text);
        Assert.Empty(spec.Headers);
    }

    [Fact]
    public void FormDataAndBasicAuth() {
        var spec = Curl.Parse("curl -u bob:secret -XPUT --data 'a=1&b=two%20words' http://localhost:8080/form");

        Assert.Equal("PUT", spec.Method);
        Assert.Equal(BodyKind.Form, spec.Body.Kind);
        Assert.Equal("two words", spec.Body.Fields[1].Value);
        Assert.Equal(AuthKind.Basic, spec.Auth.Kind);
        Assert.Equal("secret", spec.Auth.Password);
    }

    [Theory]
    [InlineData("curl -sX POST https://x.io/a", "POST")]
    [InlineData("curl -sSXDELETE https://x.io/a", "DELETE")]
    [InlineData("curl -sSLo out.bin https://x.io/a", "GET")]
    [InlineData("curl -r 0-99 https://x.io/a", "GET")]
    [InlineData("curl -kI https://x.io/a", "HEAD")]
    public void GroupedShortFlags(string cmd, string method) {
        var spec = Curl.Parse(cmd);

        Assert.Equal(method, spec.Method);
        Assert.Equal("https://x.io/a", spec.Url);
    }

    [Fact]
    public void ValuesAttachedToShortFlags() {
        var spec = Curl.Parse("curl -subob:secret -d'{\"a\":1}' -H'X-Id: 5' https://x.io/a");

        Assert.Equal("POST", spec.Method);
        Assert.Equal("https://x.io/a", spec.Url);
        Assert.Equal("{\"a\":1}", spec.Body.Text);
        Assert.Equal("bob", spec.Auth.Username);
        Assert.Equal("5", spec.Headers[0].Value);
    }

    [Fact]
    public void MultipartWithFile() {
        var spec = Curl.Parse("curl -F name=avatar -F 'file=@/tmp/a.png;type=image/png' https://x.io/upload");

        Assert.Equal(BodyKind.Multipart, spec.Body.Kind);
        Assert.False(spec.Body.Fields[0].IsFile);
        Assert.True(spec.Body.Fields[1].IsFile);
        Assert.Equal("/tmp/a.png", spec.Body.Fields[1].Value);
    }

    [Fact]
    public void AnsiQuotingAndGet() {
        var spec = Curl.Parse("curl -G $'https://x.io/s' --data-urlencode 'q=hello world' -H $'x-note: it\\'s'");

        Assert.Equal("GET", spec.Method);
        Assert.Equal("https://x.io/s?q=hello%20world", spec.Url);
        Assert.Equal("it's", spec.Headers[0].Value);
    }

    [Fact]
    public void ExportRoundTrips() {
        var spec = new RequestSpec {
            Method = "POST",
            Url = "{{base}}/items",
            Headers = [new KeyValue("X-Trace", "1"), new KeyValue("X-Off", "1", false)],
            Body = new BodySpec { Kind = BodyKind.Json, Text = "{\"name\": \"it's\"}" },
            Auth = new AuthSpec { Kind = AuthKind.Bearer, Token = "{{token}}" }
        };
        var vars = new Dictionary<string, string> { ["base"] = "https://api.x.io", ["token"] = "t0k" };

        var cmd = Curl.Export(spec, vars);
        var back = Curl.Parse(cmd);

        Assert.DoesNotContain("X-Off", cmd);
        Assert.Equal("POST", back.Method);
        Assert.Equal("https://api.x.io/items", back.Url);
        Assert.Equal(BodyKind.Json, back.Body.Kind);
        Assert.Equal("{\"name\": \"it's\"}", back.Body.Text);
        Assert.Contains(back.Headers, h => h.Value == "Bearer t0k");
    }

    [Theory]
    [InlineData(BodyKind.Json)]
    [InlineData(BodyKind.Form)]
    [InlineData(BodyKind.Multipart)]
    public void ExportKeepsGetWhenThereIsABody(BodyKind kind) {
        var spec = new RequestSpec {
            Method = "GET",
            Url = "https://api.x.io/search",
            Body = new BodySpec { Kind = kind, Text = "{\"query\": {}}", Fields = [new KeyValue("q", "1")] }
        };

        var cmd = Curl.Export(spec, new Dictionary<string, string>());

        Assert.StartsWith("curl -X GET ", cmd);
        Assert.Equal("GET", Curl.Parse(cmd).Method);
    }

    [Fact]
    public void ExportOmitsGetWithoutABody() {
        var spec = new RequestSpec { Method = "GET", Url = "https://api.x.io/items" };

        Assert.Equal("curl 'https://api.x.io/items'", Curl.Export(spec, new Dictionary<string, string>()));
    }

    [Fact]
    public void ExportKeepsOneContentTypeAndAuth() {
        var spec = new RequestSpec {
            Method = "POST",
            Url = "https://api.x.io/items",
            Headers = [new KeyValue("content-type", "application/vnd.api+json"), new KeyValue("Authorization", "old")],
            Body = new BodySpec { Kind = BodyKind.Json, Text = "{}" },
            Auth = new AuthSpec { Kind = AuthKind.Bearer, Token = "t0k" }
        };

        var back = Curl.Parse(Curl.Export(spec, new Dictionary<string, string>()));

        var types = back.Headers.Where(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).ToList();
        var auths = back.Headers.Where(h => h.Key == "Authorization").ToList();
        Assert.Equal("application/vnd.api+json", Assert.Single(types).Value);
        Assert.Equal("Bearer t0k", Assert.Single(auths).Value);
    }
}
