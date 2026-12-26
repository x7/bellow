using Bellow.Core;

namespace Bellow.Tests;

public class WorkspaceTests : IDisposable {
    readonly string dir = Path.Combine(Path.GetTempPath(), "bellow-test-" + Guid.NewGuid().ToString("n"));

    public void Dispose() {
        if(Directory.Exists(dir)) {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CreatesRenamesAndLoadsTree() {
        var ws = new Workspace(dir);
        var col = ws.CreateCollection("My API");
        var folder = ws.CreateFolder(col, "users");
        var a = ws.CreateRequest(folder, new RequestSpec { Name = "List users", Url = "https://x.io/users" });
        var b = ws.CreateRequest(folder, new RequestSpec { Name = "List users" });

        Assert.EndsWith("List users 2.json", b);

        var renamed = ws.Rename(a, "All users");
        var tree = ws.LoadTree();

        Assert.Single(tree);
        Assert.Equal("users", tree[0].Children[0].Name);
        Assert.Equal(["All users", "List users"], tree[0].Children[0].Children.Select(c => c.Name));
        Assert.Equal("https://x.io/users", ws.LoadRequest(renamed)!.Url);
        Assert.False(File.Exists(a));
    }

    [Fact]
    public void EnvironmentsRoundTripAndPrune() {
        var ws = new Workspace(dir);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev", Variables = [new KeyValue("base", "http://localhost")] }, new EnvironmentSpec { Name = "Prod" }]);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev", Variables = [new KeyValue("base", "http://localhost:1")] }]);

        var envs = ws.LoadEnvironments();

        Assert.Single(envs);
        Assert.Equal("http://localhost:1", envs[0].Variables[0].Value);
    }

    [Fact]
    public void SavingEnvironmentsKeepsFilesItCouldNotRead() {
        var broken = "<<<<<<< HEAD\n{ \"name\": \"Dev\" }\n=======\n";
        var setup = new Workspace(dir);
        setup.SaveEnvironments([new EnvironmentSpec { Name = "Old" }, new EnvironmentSpec { Name = "Prod" }]);
        var file = Path.Combine(setup.EnvironmentsDir, "Dev.json");
        File.WriteAllText(file, broken);

        var ws = new Workspace(dir);
        ws.SaveEnvironments(ws.LoadEnvironments().Where(e => e.Name != "Old"));

        Assert.Equal(broken, File.ReadAllText(file));
        Assert.Equal(["Prod"], ws.LoadEnvironments().Select(e => e.Name));

        ws.SaveEnvironments(ws.LoadEnvironments().Append(new EnvironmentSpec { Name = "Dev" }));

        Assert.Equal(broken, File.ReadAllText(file + ".bak"));
        Assert.Equal(["Dev", "Prod"], ws.LoadEnvironments().Select(e => e.Name));
    }

    [Fact]
    public void SavingEnvironmentsKeepsFilesBrokenSinceLoading() {
        var ws = new Workspace(dir);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev" }, new EnvironmentSpec { Name = "Prod" }]);
        var dev = Path.Combine(ws.EnvironmentsDir, "Dev.json");
        var prod = Path.Combine(ws.EnvironmentsDir, "Prod.json");
        File.WriteAllText(dev, "<<<<<<< HEAD");
        File.WriteAllText(prod, "<<<<<<< HEAD");

        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev" }]);

        Assert.Equal("<<<<<<< HEAD", File.ReadAllText(dev + ".bak"));
        Assert.Equal("<<<<<<< HEAD", File.ReadAllText(prod));
        Assert.Equal(["Dev"], ws.LoadEnvironments().Select(e => e.Name));
    }

    [Fact]
    public void RenamingAnEnvironmentByCaseKeepsIt() {
        var ws = new Workspace(dir);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev" }]);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "dev" }]);

        Assert.Equal(["dev"], ws.LoadEnvironments().Select(e => e.Name));
        Assert.Single(Directory.GetFiles(ws.EnvironmentsDir));
    }

    [Fact]
    public void SavingEnvironmentsKeepsFilesAddedSinceLoading() {
        var ws = new Workspace(dir);
        ws.SaveEnvironments([new EnvironmentSpec { Name = "Dev" }]);
        var envs = ws.LoadEnvironments();
        new Workspace(dir).SaveEnvironments([new EnvironmentSpec { Name = "Dev" }, new EnvironmentSpec { Name = "Staging" }]);

        ws.SaveEnvironments(envs);

        Assert.Equal(["Dev", "Staging"], ws.LoadEnvironments().Select(e => e.Name));
    }

    [Fact]
    public void ImportsPostmanCollection() {
        var json = """
        {
          "info": { "name": "Shop", "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json" },
          "item": [
            { "name": "Orders", "item": [
              { "name": "Create order", "request": {
                  "method": "POST",
                  "header": [{ "key": "X-A", "value": "1" }, { "key": "X-B", "value": "2", "disabled": true }],
                  "url": { "raw": "{{base}}/orders" },
                  "body": { "mode": "raw", "raw": "{\"id\": 1}", "options": { "raw": { "language": "json" } } },
                  "auth": { "type": "bearer", "bearer": [{ "key": "token", "value": "{{tok}}" }] }
              } }
            ] },
            { "name": "Ping", "request": "https://x.io/ping" }
          ]
        }
        """;

        Assert.True(PostmanImport.LooksLikePostman(json));

        var ws = new Workspace(dir);
        ws.Import(PostmanImport.ParseCollection(json));
        var tree = ws.LoadTree()[0];
        var order = tree.Children.First(c => c.IsFolder).Children[0].Request!;

        Assert.Equal("Shop", tree.Name);
        Assert.Equal("POST", order.Method);
        Assert.Equal(BodyKind.Json, order.Body.Kind);
        Assert.False(order.Headers[1].Enabled);
        Assert.Equal(AuthKind.Bearer, order.Auth.Kind);
        Assert.Equal("{{tok}}", order.Auth.Token);
        Assert.Contains(tree.Children, c => c.Request?.Url == "https://x.io/ping");
    }

    [Fact]
    public void MovesRequestsAndFolders() {
        var ws = new Workspace(dir);
        var col = ws.CreateCollection("A");
        var other = ws.CreateCollection("B");
        var folder = ws.CreateFolder(col, "users");
        var req = ws.CreateRequest(col, new RequestSpec { Name = "Ping" });
        ws.CreateRequest(other, new RequestSpec { Name = "Ping" });

        var moved = ws.Move(req, other);
        var movedFolder = ws.Move(folder, other);

        Assert.EndsWith(Path.Combine("B", "Ping 2.json"), moved);
        Assert.Equal("Ping", ws.LoadRequest(moved)!.Name);
        Assert.True(Directory.Exists(movedFolder));
        Assert.Empty(ws.LoadTree()[0].Children);
        Assert.Equal(moved, ws.Move(moved, other));
        Assert.Throws<InvalidOperationException>(() => ws.Move(other, movedFolder));
    }

    [Fact]
    public void PostmanExportRoundTrips() {
        var ws = new Workspace(dir);
        var col = ws.CreateCollection("Shop");
        var folder = ws.CreateFolder(col, "Orders");
        ws.CreateRequest(folder, new RequestSpec {
            Name = "Create",
            Method = "POST",
            Url = "{{base}}/orders",
            Headers = [new KeyValue("X-A", "1"), new KeyValue("X-B", "2", false)],
            Body = new BodySpec { Kind = BodyKind.Json, Text = "{\"id\": 1}" },
            Auth = new AuthSpec { Kind = AuthKind.ApiKey, KeyName = "key", KeyValue = "{{k}}", KeyPlace = ApiKeyPlace.Query },
            Notes = "makes an order"
        });
        ws.CreateRequest(col, new RequestSpec { Name = "Search", Method = "POST", Url = "/graphql", Body = new BodySpec { Kind = BodyKind.GraphQL, Text = "{ me { id } }", Variables = "{\"a\": 1}" } });
        ws.CreateRequest(col, new RequestSpec { Name = "Upload", Method = "POST", Url = "/up", Body = new BodySpec { Kind = BodyKind.Multipart, Fields = [new KeyValue("f", "~/a.png") { IsFile = true }, new KeyValue("n", "x")] } });
        ws.CreateRequest(col, new RequestSpec { Kind = RequestKind.WebSocket, Name = "Live", Url = "wss://x" });

        var tree = ws.LoadTree()[0];
        var json = PostmanExport.Collection(tree);
        var back = PostmanImport.ParseCollection(json);

        Assert.Equal(1, PostmanExport.Skipped(tree));
        Assert.Equal("Shop", back.Name);
        Assert.Equal(3, back.Children.Count);

        var create = back.Children.First(c => c.Name == "Orders").Children[0].Request!;
        Assert.Equal("POST", create.Method);
        Assert.Equal("{{base}}/orders", create.Url);
        Assert.False(create.Headers[1].Enabled);
        Assert.Equal(BodyKind.Json, create.Body.Kind);
        Assert.Equal(ApiKeyPlace.Query, create.Auth.KeyPlace);
        Assert.Equal("{{k}}", create.Auth.KeyValue);
        Assert.Equal("makes an order", create.Notes);

        var gql = back.Children.First(c => c.Name == "Search").Request!;
        Assert.Equal(BodyKind.GraphQL, gql.Body.Kind);
        Assert.Equal("{\"a\": 1}", gql.Body.Variables);

        var up = back.Children.First(c => c.Name == "Upload").Request!;
        Assert.True(up.Body.Fields[0].IsFile);
        Assert.Equal("~/a.png", up.Body.Fields[0].Value);
    }

    [Fact]
    public void PostmanEnvironmentRoundTrips() {
        var env = new EnvironmentSpec { Name = "Staging", Variables = [new KeyValue("base", "https://staging.x.io"), new KeyValue("debug", "1", false)] };

        var back = PostmanImport.ParseEnvironment(PostmanExport.Environment(env));

        Assert.Equal("Staging", back.Name);
        Assert.Equal(2, back.Variables.Count);
        Assert.Equal("https://staging.x.io", back.Variables[0].Value);
        Assert.False(back.Variables[1].Enabled);
    }
}
