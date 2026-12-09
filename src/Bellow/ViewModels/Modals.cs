using System.Collections.ObjectModel;
using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bellow.ViewModels;

public abstract partial class ModalBase : ObservableObject {
    TaskCompletionSource<bool> done = new();

    public string Title { get; init; } = "";
    public string OkLabel { get; init; } = "OK";
    public bool Danger { get; init; }
    public virtual double Width => 420;
    public virtual bool ShowCancel => true;

    [ObservableProperty] string error = "";

    public Task<bool> Result => done.Task;
    public void Reset() => done = new();
    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    protected virtual bool Validate() => true;

    protected bool Fail(string msg) {
        Error = msg;

        return false;
    }

    [RelayCommand]
    void Ok() {
        if(!Validate()) {
            return;
        }

        done.TrySetResult(true);
    }

    [RelayCommand]
    public void Cancel() => done.TrySetResult(false);
}

public partial class PromptModal : ModalBase {
    [ObservableProperty] string text = "";

    public string Message { get; init; } = "";
    public string Placeholder { get; init; } = "";

    protected override bool Validate() {
        return Text.Trim().Length > 0 || Fail("Enter a name");
    }
}

public class ConfirmModal : ModalBase {
    public string Message { get; init; } = "";
}

public class FolderOption {
    public string Label { get; init; } = "";
    public string Path { get; init; } = "";
}

public partial class SaveModal : ModalBase {
    [ObservableProperty] string name = "";
    [ObservableProperty] FolderOption? folder;
    [ObservableProperty] string collection = "";

    public List<FolderOption> Folders { get; init; } = [];
    public bool HasFolders => Folders.Count > 0;
    public bool NoFolders => Folders.Count == 0;

    protected override bool Validate() {
        if(Name.Trim().Length == 0) {
            return Fail("Enter a name");
        }

        return !HasFolders || Folder != null || Fail("Pick where to save it");
    }
}

public partial class ImportModal : ModalBase {
    readonly Func<Task<string?>> pick;

    [ObservableProperty] string text = "";

    public override double Width => 560;

    public ImportModal(Func<Task<string?>> pick) {
        this.pick = pick;
    }

    [RelayCommand]
    async Task ChooseFile() {
        var content = await pick();
        if(content != null) {
            Text = content;
        }
    }

    protected override bool Validate() {
        return Text.Trim().Length > 0 || Fail("Paste something or choose a file");
    }
}

public partial class EnvItem : ObservableObject {
    [ObservableProperty] string name;

    public KeyValueTable Table { get; } = new() { KeyHint = "Variable", ValueHint = "Value" };

    public EnvItem(EnvironmentSpec spec) {
        name = spec.Name;
        Table.Load(spec.Variables);
    }

    public EnvironmentSpec ToSpec() => new() { Name = Name.Trim(), Variables = Table.ToList() };
}

public partial class EnvironmentsModal : ModalBase {
    public ObservableCollection<EnvItem> Items { get; } = [];
    public Func<EnvironmentSpec, Task>? Export { get; init; }

    [ObservableProperty] EnvItem? selected;

    public override double Width => 760;
    public bool HasSelected => Selected != null;
    public bool Empty => Items.Count == 0;

    public EnvironmentsModal(IEnumerable<EnvironmentSpec> envs, string? select) {
        foreach(var e in envs) {
            Items.Add(new EnvItem(e));
        }

        Selected = Items.FirstOrDefault(i => i.Name == select) ?? Items.FirstOrDefault();
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Empty));
    }

    partial void OnSelectedChanged(EnvItem? value) => OnPropertyChanged(nameof(HasSelected));

    [RelayCommand]
    void Add() {
        var name = "New environment";
        for(int n = 2; Items.Any(i => i.Name == name); n++) {
            name = $"New environment {n}";
        }

        var item = new EnvItem(new EnvironmentSpec { Name = name });
        Items.Add(item);
        Selected = item;
    }

    [RelayCommand]
    void Remove(EnvItem item) {
        var idx = Items.IndexOf(item);
        Items.Remove(item);
        Selected = Items.Count == 0 ? null : Items[Math.Min(idx, Items.Count - 1)];
    }

    [RelayCommand]
    async Task ExportOne(EnvItem item) {
        if(Export != null) {
            await Export(item.ToSpec());
        }
    }

    protected override bool Validate() {
        var names = Items.Select(i => i.Name.Trim()).ToList();
        if(names.Any(n => n.Length == 0)) {
            return Fail("Every environment needs a name");
        }

        if(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count) {
            return Fail("Two environments have the same name");
        }

        return true;
    }
}

public partial class SettingsModal : ModalBase {
    [ObservableProperty] bool dark;
    [ObservableProperty] decimal? timeout;
    [ObservableProperty] bool followRedirects;
    [ObservableProperty] bool verifyTls;
    [ObservableProperty] bool sendUserAgent;
    [ObservableProperty] string proxy = "";

    public string DataFolder { get; init; } = "";
    public override double Width => 500;
    public Action? ClearCookies { get; init; }
    public Action? ClearHistory { get; init; }

    public SettingsModal(Settings s) {
        dark = s.Theme != "light";
        timeout = s.TimeoutSeconds;
        followRedirects = s.FollowRedirects;
        verifyTls = s.VerifyTls;
        sendUserAgent = s.SendUserAgent;
        proxy = s.Proxy;
    }

    public void ApplyTo(Settings s) {
        s.Theme = Dark ? "dark" : "light";
        s.TimeoutSeconds = (int)Math.Clamp(Timeout ?? 30, 1, 3600);
        s.FollowRedirects = FollowRedirects;
        s.VerifyTls = VerifyTls;
        s.SendUserAgent = SendUserAgent;
        s.Proxy = Proxy.Trim();
    }

    [RelayCommand]
    void WipeCookies() => ClearCookies?.Invoke();

    [RelayCommand]
    void WipeHistory() => ClearHistory?.Invoke();
}

public partial class CodeModal : ModalBase {
    readonly Func<string, Task> copy;
    readonly Func<CodeLang, string> generate;

    [ObservableProperty] CodeLang lang;
    [ObservableProperty] string code;

    public Action<CodeLang>? Remember { get; init; }
    public string Syntax => CodeGen.Syntax(Lang);
    public override double Width => 760;
    public override bool ShowCancel => false;

    public CodeModal(Func<CodeLang, string> generate, CodeLang lang, Func<string, Task> copy) {
        this.generate = generate;
        this.copy = copy;
        this.lang = lang;
        code = generate(lang);
    }

    partial void OnLangChanged(CodeLang value) {
        Code = generate(value);
        OnPropertyChanged(nameof(Syntax));
        Remember?.Invoke(value);
    }

    [RelayCommand]
    Task CopyCode() => copy(Code);
}

public partial class RunItem : ObservableObject {
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public RequestSpec Spec { get; init; } = new();
    public string Method => Spec.Kind == RequestKind.WebSocket ? "WS" : Spec.Method;

    [ObservableProperty] string status = "";
    [ObservableProperty] string time = "";
    [ObservableProperty] int code = -1;
    [ObservableProperty] string error = "";
    [ObservableProperty] bool running;
    [ObservableProperty] bool skipped;

    public bool HasError => Error.Length > 0;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));
}

public partial class RunnerModal : ModalBase {
    readonly Func<RequestSpec, CancellationToken, Task<ResponseData>> send;
    CancellationTokenSource? cts;

    public ObservableCollection<RunItem> Items { get; } = [];
    public Action<RunItem>? Open { get; init; }
    public string Message { get; init; } = "";
    public override double Width => 720;
    public override bool ShowCancel => false;

    [ObservableProperty] bool isRunning;
    [ObservableProperty] string summary = "";

    public RunnerModal(IEnumerable<RunItem> items, Func<RequestSpec, CancellationToken, Task<ResponseData>> send) {
        this.send = send;
        foreach(var it in items) {
            Items.Add(it);
        }
    }

    public bool IsIdle => !IsRunning;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(IsIdle));

    [RelayCommand]
    async Task Run() {
        if(IsRunning) {
            return;
        }

        foreach(var it in Items) {
            it.Status = "";
            it.Skipped = false;
            it.Time = "";
            it.Code = -1;
            it.Error = "";
        }

        IsRunning = true;
        cts = new CancellationTokenSource();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach(var it in Items) {
            if(cts.IsCancellationRequested) {
                break;
            }

            await RunOne(it, cts.Token);
            Summary = Tally(watch.Elapsed);
        }

        IsRunning = false;
        Summary = Tally(watch.Elapsed);
    }

    async Task RunOne(RunItem it, CancellationToken ct) {
        if(it.Spec.Kind == RequestKind.WebSocket) {
            it.Skipped = true;
            return;
        }

        it.Running = true;
        var res = await send(it.Spec, ct);
        it.Running = false;
        it.Time = Units.Millis(res.Total);
        it.Code = res.Ok ? res.Status : 0;
        it.Status = res.Ok ? $"{res.Status} {res.Reason}".Trim() : "Failed";
        it.Error = res.Error ?? "";
    }

    string Tally(TimeSpan elapsed) {
        var ok = Items.Count(i => i.Code is >= 200 and < 400);
        var bad = Items.Count(i => i.Code == 0 || i.Code >= 400);
        var left = Items.Count(i => i.Code == -1 && !i.Skipped);
        var ret = $"{ok} passed, {bad} failed";
        if(left > 0 && !IsRunning) {
            ret += $", {left} not run";
        }

        return ret + " in " + Units.Millis(elapsed);
    }

    [RelayCommand]
    public void Stop() => cts?.Cancel();

    [RelayCommand]
    void OpenItem(RunItem it) {
        Stop();
        Open?.Invoke(it);
    }
}
