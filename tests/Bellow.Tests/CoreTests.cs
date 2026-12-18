using Bellow.Core;

namespace Bellow.Tests;

public class CoreTests {
    [Fact]
    public void ResolvesVariablesAndLeavesUnknown() {
        var vars = new Dictionary<string, string> { ["host"] = "example.com" };

        Assert.Equal("https://example.com/{{nope}}", Variables.Resolve("https://{{ host }}/{{nope}}", vars));
        Assert.Equal(["nope"], Variables.Missing("{{host}} {{nope}} {{nope}}", vars));
        Assert.Equal(36, Variables.Resolve("{{$guid}}", vars).Length);
    }

    [Fact]
    public void QueryParseAndBuild() {
        var url = "https://x.io/a?q=hello%20world&flag&n=1#top";
        var pars = QueryString.Parse(url);

        Assert.Equal(3, pars.Count);
        Assert.Equal("hello world", pars[0].Value);
        Assert.Equal("flag", pars[1].Key);

        pars[2].Enabled = false;
        pars.Add(new KeyValue("token", "{{token}}"));

        Assert.Equal("https://x.io/a?q=hello%20world&flag&token={{token}}#top", QueryString.Build(url, pars));
    }

    [Fact]
    public void QueryBuildKeepsSpacedVariables() {
        var vars = new Dictionary<string, string> { ["term"] = "cats" };
        var url = "https://x.io/search?q={{ term }}&page=1";
        var rebuilt = QueryString.Build(url, QueryString.Parse(url));

        Assert.Equal(url, rebuilt);
        Assert.Equal("https://x.io/search?q=cats&page=1", Variables.Resolve(rebuilt, vars));
    }

    [Fact]
    public void PrettyJsonKeepsNumbersAndUnicode() {
        var pretty = Format.PrettyJson("{\"n\":12345678901234567890,\"s\":\"héllo\"}");

        Assert.NotNull(pretty);
        Assert.Contains("12345678901234567890", pretty);
        Assert.Contains("héllo", pretty);
        Assert.Contains("\n", pretty);
        Assert.Null(Format.PrettyJson("{nope"));
    }

    [Fact]
    public void DetectsFormats() {
        Assert.Equal(BodyFormat.Json, Format.Detect("application/problem+json", []));
        Assert.Equal(BodyFormat.Image, Format.Detect("image/png", []));
        Assert.Equal(BodyFormat.Json, Format.Detect("", "[1,2]"u8.ToArray()));
        Assert.Equal(BodyFormat.Html, Format.Detect("", "<!doctype html><html>"u8.ToArray()));
        Assert.Equal(BodyFormat.Binary, Format.Detect("", [1, 0, 2]));
    }

    [Fact]
    public void JsonErrorPointsAtLine() {
        Assert.Null(Format.JsonError("{\"a\": 1}"));
        Assert.Null(Format.JsonError("{\"a\": {{num}}}"));
        Assert.StartsWith("Line 2", Format.JsonError("{\n\"a\": }"));
    }

    [Fact]
    public void DecodesLegacyCharsets() {
        Assert.Equal("Café €5", Format.Decode([0x43, 0x61, 0x66, 0xe9, 0x20, 0x80, 0x35], "text/html; charset=windows-1252"));
        Assert.Equal("こんにちは", Format.Decode([0x82, 0xb1, 0x82, 0xf1, 0x82, 0xc9, 0x82, 0xbf, 0x82, 0xcd], "text/plain; charset=Shift_JIS"));
        Assert.Equal("héllo", Format.Decode("héllo"u8.ToArray(), "application/json"));
    }
}
