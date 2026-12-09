namespace Bellow.Core;

public enum BodyKind { None, Json, Xml, Text, Form, Multipart, GraphQL }

public enum AuthKind { None, Bearer, Basic, ApiKey }

public enum ApiKeyPlace { Header, Query }

public enum RequestKind { Http, WebSocket }

public class KeyValue {
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool IsFile { get; set; }

    public KeyValue() { }

    public KeyValue(string key, string value, bool enabled = true) {
        Key = key;
        Value = value;
        Enabled = enabled;
    }

    public KeyValue Clone() => new(Key, Value, Enabled) { IsFile = IsFile };
}

public class AuthSpec {
    public AuthKind Kind { get; set; }
    public string Token { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string KeyName { get; set; } = "";
    public string KeyValue { get; set; } = "";
    public ApiKeyPlace KeyPlace { get; set; }

    public AuthSpec Clone() => (AuthSpec)MemberwiseClone();
}

public class BodySpec {
    public BodyKind Kind { get; set; }
    public string Text { get; set; } = "";
    public string Variables { get; set; } = "";
    public List<KeyValue> Fields { get; set; } = [];

    public BodySpec Clone() => new() {
        Kind = Kind,
        Text = Text,
        Variables = Variables,
        Fields = Fields.Select(f => f.Clone()).ToList()
    };
}

public class RequestSpec {
    public RequestKind Kind { get; set; }
    public string Name { get; set; } = "Untitled";
    public string Method { get; set; } = "GET";
    public string Url { get; set; } = "";
    public List<KeyValue> Headers { get; set; } = [];
    public BodySpec Body { get; set; } = new();
    public AuthSpec Auth { get; set; } = new();
    public string Notes { get; set; } = "";

    public RequestSpec Clone() => new() {
        Kind = Kind,
        Name = Name,
        Method = Method,
        Url = Url,
        Headers = Headers.Select(h => h.Clone()).ToList(),
        Body = Body.Clone(),
        Auth = Auth.Clone(),
        Notes = Notes
    };
}

public class EnvironmentSpec {
    public string Name { get; set; } = "";
    public List<KeyValue> Variables { get; set; } = [];
}

public class HistoryEntry {
    public DateTime At { get; set; }
    public int Status { get; set; }
    public long Millis { get; set; }
    public RequestSpec Request { get; set; } = new();
}

public class Settings {
    public string Theme { get; set; } = "dark";
    public int TimeoutSeconds { get; set; } = 30;
    public bool FollowRedirects { get; set; } = true;
    public bool VerifyTls { get; set; } = true;
    public bool SendUserAgent { get; set; } = true;
    public int HistoryLimit { get; set; } = 300;
    public string Proxy { get; set; } = "";
    public bool Seeded { get; set; }
    public CodeLang CodeLang { get; set; }
    public bool WrapResponse { get; set; }
}

public class SessionTab {
    public string? Path { get; set; }
    public RequestSpec Request { get; set; } = new();
    public bool Dirty { get; set; }
}

public class Session {
    public List<SessionTab> Tabs { get; set; } = [];
    public int Active { get; set; }
    public string? Environment { get; set; }
    public double SidebarWidth { get; set; } = 270;
    public double RequestRatio { get; set; } = 0.45;
    public List<string>? Expanded { get; set; }
}
