using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Threading;
using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bellow.ViewModels;

public enum RequestSection { Params, Headers, Body, Auth, Notes, Message }

public partial class WsLine : ObservableObject {
    public WsMessage Msg { get; }
    public string Time => Msg.At.ToString("HH:mm:ss");
    public string Arrow => Msg.Direction switch {
        WsDirection.Sent => "↑",
        WsDirection.Received => "↓",
        _ => "•"
    };
    public string Text => Msg.Text;
    public bool IsSent => Msg.Direction == WsDirection.Sent;
    public bool IsReceived => Msg.Direction == WsDirection.Received;
    public bool IsInfo => Msg.Direction == WsDirection.Info;
    public bool IsError => Msg.Direction == WsDirection.Error;

    public WsLine(WsMessage msg) {
        Msg = msg;
    }
}

public partial class RequestTab : ObservableObject {
    public static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    readonly MainViewModel owner;
    string snapshot = "";
    bool syncing;
    CancellationTokenSource? cts;
    WsClient? ws;

    public KeyValueTable Params { get; } = new();
    public KeyValueTable Headers { get; } = new() { KeyHint = "Header", ValueHint = "Value" };
    public KeyValueTable Fields { get; } = new() { AllowFiles = true };
    public ObservableCollection<WsLine> WsLog { get; } = [];
    public string[] MethodList => Methods;

    [ObservableProperty] string? path;
    [ObservableProperty] string name = "Untitled";
    [ObservableProperty] string method = "GET";
    [ObservableProperty] string url = "";
    [ObservableProperty] RequestKind kind;
    [ObservableProperty] BodyKind bodyKind;
    [ObservableProperty] string bodyText = "";
    [ObservableProperty] string bodyVariables = "";
    [ObservableProperty] AuthKind authKind;
    [ObservableProperty] string token = "";
    [ObservableProperty] string username = "";
    [ObservableProperty] string password = "";
    [ObservableProperty] string keyName = "";
    [ObservableProperty] string keyValue = "";
    [ObservableProperty] ApiKeyPlace keyPlace;
    [ObservableProperty] string notes = "";
    [ObservableProperty] RequestSection section = RequestSection.Params;
    [ObservableProperty] bool dirty;
    [ObservableProperty] bool isActive;
    [ObservableProperty] bool isSending;
    [ObservableProperty] bool wsConnected;
    [ObservableProperty] string wsMessage = "";
    [ObservableProperty] ResponseViewModel? response;
    [ObservableProperty] string warning = "";
    [ObservableProperty] string bodyError = "";
    [ObservableProperty] string? resolvedUrl;
    [ObservableProperty] string preview = "";

    public RequestTab(MainViewModel owner, RequestSpec spec, string? path) {
        this.owner = owner;
        Load(spec);
        Path = path;
        snapshot = Snapshot();
        Dirty = false;
        Params.Changed += OnParamsChanged;
        Headers.Changed += Touch;
        Fields.Changed += Touch;
    }

    public bool IsHttp => Kind == RequestKind.Http;
    public bool IsWs => Kind == RequestKind.WebSocket;
    public string MethodLabel => IsWs ? "WS" : Method;
    public string DisplayName => Path == null && Name == "Untitled" && Url.Trim().Length > 0 ? Curl.NameFromUrl(Url) : Name;
    public string HeadersLabel => Headers.ActiveCount > 0 ? $"Headers {Headers.ActiveCount}" : "Headers";
    public string ParamsLabel => Params.ActiveCount > 0 ? $"Params {Params.ActiveCount}" : "Params";
    public string SendLabel => IsWs ? (WsConnected ? "Disconnect" : "Connect") : (IsSending ? "Cancel" : "Send");
    public bool HasResponse => Response != null;
    public string WsHint => WsConnected ? "Ctrl+Enter sends. {{variables}} are filled in first." : "Connect first, then send text messages.";
    public bool NoResponse => Response == null && !IsSending;
    public bool HasWarning => Warning.Length > 0;
    public bool BodyIsText => BodyKind is BodyKind.Json or BodyKind.Xml or BodyKind.Text;
    public bool BodyIsFields => BodyKind is BodyKind.Form or BodyKind.Multipart;
    public bool BodyIsNone => BodyKind == BodyKind.None;
    public bool BodyIsGraphQl => BodyKind == BodyKind.GraphQL;
    public bool CanFormat => BodyKind is BodyKind.Json or BodyKind.GraphQL;
    public bool HasBodyError => BodyError.Length > 0;
    public string BodySyntax => BodyKind switch {
        BodyKind.Json => "json",
        BodyKind.Xml => "xml",
        _ => "text"
    };

    public void Load(RequestSpec spec) {
        syncing = true;
        Kind = spec.Kind;
        Name = spec.Name;
        Method = spec.Method.ToUpperInvariant();
        Url = spec.Url;
        Params.Load(QueryString.Parse(spec.Url));
        Headers.Load(spec.Headers);
        BodyKind = spec.Body.Kind;
        BodyText = spec.Body.Text;
        BodyVariables = spec.Body.Variables;
        Fields.Load(spec.Body.Fields);
        AuthKind = spec.Auth.Kind;
        Token = spec.Auth.Token;
        Username = spec.Auth.Username;
        Password = spec.Auth.Password;
        KeyName = spec.Auth.KeyName;
        KeyValue = spec.Auth.KeyValue;
        KeyPlace = spec.Auth.KeyPlace;
        Notes = spec.Notes;
        Section = Kind == RequestKind.WebSocket ? RequestSection.Message : RequestSection.Params;
        syncing = false;
        Refresh();
    }

    public RequestSpec ToSpec() {
        return new RequestSpec {
            Kind = Kind,
            Name = Name,
            Method = Method,
            Url = Url,
            Headers = Headers.ToList(),
            Body = new BodySpec { Kind = BodyKind, Text = BodyText, Variables = BodyVariables, Fields = Fields.ToList() },
            Auth = new AuthSpec {
                Kind = AuthKind,
                Token = Token,
                Username = Username,
                Password = Password,
                KeyName = KeyName,
                KeyValue = KeyValue,
                KeyPlace = KeyPlace
            },
            Notes = Notes
        };
    }

    string Snapshot() => JsonSerializer.Serialize(ToSpec(), BellowJson.Default.RequestSpec);

    public void MarkSaved(string file) {
        Path = file;
        snapshot = Snapshot();
        Dirty = false;
        OnPropertyChanged(nameof(DisplayName));
    }

    public void MarkDirtyFrom(RequestSpec? saved) {
        snapshot = saved == null ? "" : JsonSerializer.Serialize(saved, BellowJson.Default.RequestSpec);
        Dirty = Snapshot() != snapshot;
    }

    void Touch() {
        if(syncing) {
            return;
        }

        Refresh();
    }

    public void Refresh() {
        Dirty = Snapshot() != snapshot;
        OnPropertyChanged(nameof(HeadersLabel));
        OnPropertyChanged(nameof(ParamsLabel));
        OnPropertyChanged(nameof(DisplayName));
        UpdateWarning();
        owner.SaveSessionSoon();
    }

    public void UpdateWarning() {
        var vars = owner.Vars;
        var texts = new List<string> { Url, BodyText, BodyVariables, Token, Username, Password, KeyValue };
        texts.AddRange(Headers.ToList().Where(h => h.Enabled).Select(h => h.Key + h.Value));
        texts.AddRange(Fields.ToList().Where(f => f.Enabled).Select(f => f.Value));

        var missing = texts.SelectMany(t => Variables.Missing(t, vars)).Distinct().ToList();
        var names = string.Join(", ", missing.Select(m => "{{" + m + "}}"));
        var where = owner.SelectedEnv?.Spec == null ? "(no environment selected)" : "in " + owner.EnvironmentLabel;
        Warning = missing.Count == 0 ? "" : $"Not defined {where}: {names}";
        ResolvedUrl = Url.Contains("{{") ? Variables.Resolve(Url, vars) : null;
        Preview = Url.Trim().Length == 0 ? "" : MethodLabel + "  " + (ResolvedUrl ?? Url.Trim());
    }

    void OnParamsChanged() {
        if(syncing) {
            return;
        }

        syncing = true;
        Url = QueryString.Build(Url, Params.ToList());
        syncing = false;
        Refresh();
    }

    partial void OnUrlChanged(string? oldValue, string newValue) {
        if(syncing) {
            return;
        }

        var value = newValue;
        var pasted = value.Length - (oldValue?.Length ?? 0) > 1;
        if(pasted && Curl.LooksLikeCurl(value)) {
            Dispatcher.UIThread.Post(() => ImportCurl(value));
            return;
        }

        syncing = true;
        var disabled = Params.ToList().Where(p => !p.Enabled);
        Params.Load(QueryString.Parse(value).Concat(disabled));
        syncing = false;
        Refresh();
    }

    void ImportCurl(string text) {
        var spec = Curl.Parse(text);
        if(Path != null || Name != "Untitled") {
            spec.Name = Name;
        }

        Load(spec);
        owner.Toast("Imported from curl");
    }

    partial void OnMethodChanged(string value) {
        OnPropertyChanged(nameof(MethodLabel));
        Touch();
    }

    partial void OnNameChanged(string value) => Touch();
    partial void OnBodyTextChanged(string value) {
        UpdateBodyError();
        Touch();
    }

    partial void OnBodyVariablesChanged(string value) {
        UpdateBodyError();
        Touch();
    }

    void UpdateBodyError() {
        BodyError = BodyKind switch {
            BodyKind.Json => Format.JsonError(BodyText) ?? "",
            BodyKind.GraphQL when BodyVariables.Trim().Length > 0 => Format.JsonError(BodyVariables) is string e ? "Variables: " + e : "",
            _ => ""
        };
    }

    partial void OnBodyKindChanged(BodyKind value) {
        OnPropertyChanged(nameof(BodyIsText));
        OnPropertyChanged(nameof(BodyIsFields));
        OnPropertyChanged(nameof(BodyIsNone));
        OnPropertyChanged(nameof(BodyIsGraphQl));
        OnPropertyChanged(nameof(CanFormat));
        OnPropertyChanged(nameof(BodySyntax));
        UpdateBodyError();
        if(value == BodyKind.GraphQL && Method == "GET" && !syncing) {
            Method = "POST";
        }

        Touch();
    }

    partial void OnBodyErrorChanged(string value) => OnPropertyChanged(nameof(HasBodyError));
    partial void OnAuthKindChanged(AuthKind value) => Touch();
    partial void OnTokenChanged(string value) => Touch();
    partial void OnUsernameChanged(string value) => Touch();
    partial void OnPasswordChanged(string value) => Touch();
    partial void OnKeyNameChanged(string value) => Touch();
    partial void OnKeyValueChanged(string value) => Touch();
    partial void OnKeyPlaceChanged(ApiKeyPlace value) => Touch();
    partial void OnNotesChanged(string value) => Touch();
    partial void OnPathChanged(string? value) => OnPropertyChanged(nameof(DisplayName));
    partial void OnWarningChanged(string value) => OnPropertyChanged(nameof(HasWarning));

    partial void OnKindChanged(RequestKind value) {
        OnPropertyChanged(nameof(IsHttp));
        OnPropertyChanged(nameof(IsWs));
        OnPropertyChanged(nameof(MethodLabel));
        OnPropertyChanged(nameof(SendLabel));
    }

    partial void OnIsSendingChanged(bool value) {
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(NoResponse));
    }

    partial void OnResponseChanged(ResponseViewModel? value) {
        OnPropertyChanged(nameof(HasResponse));
        OnPropertyChanged(nameof(NoResponse));
    }

    partial void OnWsConnectedChanged(bool value) {
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(WsHint));
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task Send() {
        if(IsWs) {
            await ToggleSocket();
            return;
        }

        if(IsSending) {
            cts?.Cancel();
            return;
        }

        if(Curl.LooksLikeCurl(Url)) {
            ImportCurl(Url);
        }

        IsSending = true;
        cts = new CancellationTokenSource();
        var spec = ToSpec();
        var res = await owner.Engine.Send(spec, owner.Vars, cts.Token);
        Response = await ResponseViewModel.Build(res, owner.Settings.WrapResponse, owner.RememberWrap);
        IsSending = false;
        owner.AddHistory(spec, res.Status, res.Total);
    }

    [RelayCommand]
    void Beautify() {
        var gql = BodyKind == BodyKind.GraphQL;
        var pretty = Format.PrettyJson(gql ? BodyVariables : BodyText);
        if(pretty == null) {
            owner.Toast(gql ? "Variables aren't valid JSON" : "Body isn't valid JSON");
            return;
        }

        if(gql) {
            BodyVariables = pretty;
            return;
        }

        BodyText = pretty;
    }

    async Task ToggleSocket() {
        if(WsConnected || ws != null) {
            await CloseSocket();
            return;
        }

        var cur = new WsClient();
        cur.Message += m => Dispatcher.UIThread.Post(() => WsLog.Add(new WsLine(m)));
        cur.Closed += () => Dispatcher.UIThread.Post(() => OnSocketClosed(cur));
        ws = cur;
        WsConnected = true;
        var spec = ToSpec();
        await cur.Connect(spec, owner.Vars, owner.Settings);
        owner.AddHistory(spec, cur.Connected ? 101 : 0, TimeSpan.Zero);
    }

    void OnSocketClosed(WsClient closed) {
        if(ws != closed) {
            return;
        }

        WsConnected = false;
        ws = null;
    }

    public async Task CloseSocket() {
        var cur = ws;
        ws = null;
        WsConnected = false;
        if(cur != null) {
            await cur.DisposeAsync();
        }
    }

    [RelayCommand]
    async Task SendWs() {
        if(ws == null || !ws.Connected || WsMessage.Length == 0) {
            return;
        }

        await ws.Send(Variables.Resolve(WsMessage, owner.Vars));
    }

    [RelayCommand]
    void ClearLog() => WsLog.Clear();

    [RelayCommand]
    void Close() => owner.CloseTab(this);

    [RelayCommand]
    void CloseOthers() => owner.CloseTabs(owner.Tabs.Where(t => t != this).ToList());

    [RelayCommand]
    void CloseAll() => owner.CloseTabs(owner.Tabs.ToList());

    [RelayCommand]
    void Duplicate() => owner.DuplicateTab(this);

    [RelayCommand]
    void Select() => owner.ActiveTab = this;
}
