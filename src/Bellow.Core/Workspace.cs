using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Bellow.Core;

public class TreeNode {
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsFolder { get; set; }
    public RequestSpec? Request { get; set; }
    public List<TreeNode> Children { get; set; } = [];
}

public class Workspace {
    // Environment files this workspace has read or written. Saving never deletes or overwrites any other file.
    readonly HashSet<string> known = new(FileNames);

    static StringComparer FileNames => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    public string Root { get; }
    public string CollectionsDir => Path.Combine(Root, "collections");
    public string EnvironmentsDir => Path.Combine(Root, "environments");

    public Workspace(string? root = null) {
        Root = root ?? DefaultRoot();
        Directory.CreateDirectory(CollectionsDir);
        Directory.CreateDirectory(EnvironmentsDir);
    }

    static string DefaultRoot() {
        var env = Environment.GetEnvironmentVariable("BELLOW_HOME");
        if(!string.IsNullOrWhiteSpace(env)) {
            return env;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bellow");
    }

    public Settings LoadSettings() => Read(Path.Combine(Root, "settings.json"), BellowJson.Default.Settings) ?? new Settings();
    public void SaveSettings(Settings s) => Write(Path.Combine(Root, "settings.json"), s, BellowJson.Default.Settings);

    public Session LoadSession() => Read(Path.Combine(Root, "session.json"), BellowJson.Default.Session) ?? new Session();
    public void SaveSession(Session s) => Write(Path.Combine(Root, "session.json"), s, BellowJson.Default.Session);

    public List<HistoryEntry> LoadHistory() => Read(Path.Combine(Root, "history.json"), BellowJson.Default.ListHistoryEntry) ?? [];
    public void SaveHistory(List<HistoryEntry> h) => Write(Path.Combine(Root, "history.json"), h, BellowJson.Default.ListHistoryEntry);

    public List<EnvironmentSpec> LoadEnvironments() {
        var ret = new List<EnvironmentSpec>();
        foreach(var file in Directory.EnumerateFiles(EnvironmentsDir, "*.json")) {
            if(Read(file, BellowJson.Default.EnvironmentSpec) is { } env) {
                known.Add(file);
                ret.Add(env);
            }
        }

        return ret.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void SaveEnvironments(IEnumerable<EnvironmentSpec> envs) {
        var keep = new HashSet<string>(FileNames);
        foreach(var env in envs) {
            var file = Path.Combine(EnvironmentsDir, Paths.SafeName(env.Name) + ".json");
            keep.Add(file);
            if(File.Exists(file) && !Owns(file)) {
                File.Move(file, Unique(EnvironmentsDir, Path.GetFileName(file), ".bak"));
            }

            Write(file, env, BellowJson.Default.EnvironmentSpec);
            known.Add(file);
        }

        foreach(var stale in Directory.EnumerateFiles(EnvironmentsDir, "*.json").Where(f => !keep.Contains(f) && Owns(f))) {
            File.Delete(stale);
            known.Remove(stale);
        }
    }

    bool Owns(string file) => known.Contains(file) && Read(file, BellowJson.Default.EnvironmentSpec) != null;

    public List<TreeNode> LoadTree() {
        return Directory.EnumerateDirectories(CollectionsDir)
            .OrderBy(d => System.IO.Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
            .Select(LoadFolder)
            .ToList();
    }

    public TreeNode LoadFolder(string dir) {
        var node = new TreeNode { Name = System.IO.Path.GetFileName(dir), Path = dir, IsFolder = true };
        foreach(var sub in Directory.EnumerateDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)) {
            node.Children.Add(LoadFolder(sub));
        }

        var requests = Directory.EnumerateFiles(dir, "*.json")
            .Select(f => (File: f, Spec: Read(f, BellowJson.Default.RequestSpec)))
            .Where(r => r.Spec != null)
            .OrderBy(r => r.Spec!.Name, StringComparer.OrdinalIgnoreCase);

        foreach(var r in requests) {
            node.Children.Add(new TreeNode { Name = r.Spec!.Name, Path = r.File, Request = r.Spec });
        }

        return node;
    }

    public RequestSpec? LoadRequest(string path) => Read(path, BellowJson.Default.RequestSpec);

    public void SaveRequest(string path, RequestSpec spec) => Write(path, spec, BellowJson.Default.RequestSpec);

    public string CreateCollection(string name) {
        var dir = Unique(CollectionsDir, Paths.SafeName(name), "");
        Directory.CreateDirectory(dir);

        return dir;
    }

    public string CreateFolder(string parent, string name) {
        var dir = Unique(parent, Paths.SafeName(name), "");
        Directory.CreateDirectory(dir);

        return dir;
    }

    public string CreateRequest(string folder, RequestSpec spec) {
        var file = Unique(folder, Paths.SafeName(spec.Name), ".json");
        SaveRequest(file, spec);

        return file;
    }

    public string Rename(string path, string name) {
        var parent = System.IO.Path.GetDirectoryName(path)!;
        if(Directory.Exists(path)) {
            var target = Unique(parent, Paths.SafeName(name), "", path);
            if(target != path) {
                Directory.Move(path, target);
            }

            return target;
        }

        var spec = LoadRequest(path) ?? new RequestSpec();
        spec.Name = name;
        var file = Unique(parent, Paths.SafeName(name), ".json", path);
        SaveRequest(file, spec);
        if(file != path) {
            File.Delete(path);
        }

        return file;
    }

    public void Delete(string path) {
        if(Directory.Exists(path)) {
            Directory.Delete(path, true);
            return;
        }

        File.Delete(path);
    }

    public string Move(string path, string folder) {
        var parent = System.IO.Path.GetDirectoryName(path);
        if(parent == folder) {
            return path;
        }

        if(!Directory.Exists(path)) {
            var file = Unique(folder, System.IO.Path.GetFileNameWithoutExtension(path), ".json");
            File.Move(path, file);

            return file;
        }

        if(folder == path || folder.StartsWith(path + System.IO.Path.DirectorySeparatorChar)) {
            throw new InvalidOperationException("A folder can't go inside itself");
        }

        var target = Unique(folder, System.IO.Path.GetFileName(path), "");
        Directory.Move(path, target);

        return target;
    }

    public string Duplicate(string path) {
        var spec = LoadRequest(path) ?? new RequestSpec();
        spec.Name += " copy";

        return CreateRequest(System.IO.Path.GetDirectoryName(path)!, spec);
    }

    public string Import(ImportedItem item) {
        var dir = CreateCollection(item.Name);
        WriteImported(dir, item.Children);

        return dir;
    }

    void WriteImported(string dir, List<ImportedItem> items) {
        foreach(var it in items) {
            if(it.Request != null) {
                CreateRequest(dir, it.Request);
                continue;
            }

            WriteImported(CreateFolder(dir, it.Name), it.Children);
        }
    }

    public void SeedExamples() {
        var dir = CreateCollection("Examples");
        var get = new RequestSpec { Name = "Query parameters", Url = "https://httpbin.org/get?hello=world&page=2" };
        var post = new RequestSpec {
            Name = "Post JSON",
            Method = "POST",
            Url = "{{base}}/post",
            Body = new BodySpec { Kind = BodyKind.Json, Text = "{\n  \"name\": \"Bellow\",\n  \"id\": \"{{$guid}}\",\n  \"tags\": [\"api\", \"client\"]\n}" }
        };
        var bearer = new RequestSpec {
            Name = "Bearer auth",
            Url = "{{base}}/bearer",
            Auth = new AuthSpec { Kind = AuthKind.Bearer, Token = "{{token}}" }
        };

        CreateRequest(dir, get);
        CreateRequest(dir, post);
        CreateRequest(dir, bearer);
        CreateRequest(dir, new RequestSpec { Name = "Image response", Url = "{{base}}/image/png" });
        CreateRequest(dir, new RequestSpec { Name = "Fetch a post", Url = "https://jsonplaceholder.typicode.com/posts/1" });
        CreateRequest(dir, new RequestSpec { Kind = RequestKind.WebSocket, Name = "WebSocket echo", Url = "wss://echo.websocket.org" });

        var env = new EnvironmentSpec {
            Name = "httpbin",
            Variables = [new KeyValue("base", "https://httpbin.org"), new KeyValue("token", "my-secret-token")]
        };
        SaveEnvironments(LoadEnvironments().Append(env));
    }

    static string Unique(string dir, string stem, string ext, string? current = null) {
        var candidate = System.IO.Path.Combine(dir, stem + ext);
        for(int n = 2; Exists(candidate) && candidate != current; n++) {
            candidate = System.IO.Path.Combine(dir, $"{stem} {n}{ext}");
        }

        return candidate;
    }

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    static T? Read<T>(string path, JsonTypeInfo<T> info) where T : class {
        if(!File.Exists(path)) {
            return null;
        }

        try {
            return JsonSerializer.Deserialize(File.ReadAllText(path), info);
        } catch(JsonException) {
            return null;
        }
    }

    static void Write<T>(string path, T value, JsonTypeInfo<T> info) {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, info) + "\n");
        File.Move(tmp, path, true);
    }
}
