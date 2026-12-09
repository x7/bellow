using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bellow.ViewModels;

public interface IUiHost {
    Task<string?> PickOpenText(string title);
    Task<string?> PickSavePath(string title, string suggested);
    Task CopyText(string text);
    void FocusUrl();
    void CaptureLayout(Session session);
}

public enum SidebarMode { Collections, History }

public class EnvOption {
    public string Name { get; init; } = "";
    public EnvironmentSpec? Spec { get; init; }
}

public partial class MainViewModel : ObservableObject {
    readonly Workspace ws;
    readonly HashSet<string> expanded = [];
    readonly DispatcherTimer sessionTimer;
    readonly DispatcherTimer toastTimer;
    List<TreeNode> tree = [];
    List<HistoryEntry> history;
    List<EnvironmentSpec> environments;

    public IUiHost? Host { get; set; }
    public Settings Settings { get; }
    public HttpEngine Engine { get; }
    public Session Session { get; }

    public ObservableCollection<RequestTab> Tabs { get; } = [];
    public ObservableCollection<SidebarRow> Rows { get; } = [];
    public ObservableCollection<HistoryGroup> HistoryGroups { get; } = [];
    public ObservableCollection<EnvOption> EnvOptions { get; } = [];
    public ObservableCollection<HistoryRow> Recent { get; } = [];

    [ObservableProperty] RequestTab? activeTab;
    [ObservableProperty] SidebarMode sidebarMode = SidebarMode.Collections;
    [ObservableProperty] string filter = "";
    [ObservableProperty] EnvOption? selectedEnv;
    [ObservableProperty] ModalBase? modal;
    [ObservableProperty] string toastText = "";
    [ObservableProperty] bool toastVisible;

    public Dictionary<string, string> Vars { get; private set; } = [];

    public MainViewModel(Workspace workspace) {
        ws = workspace;
        Settings = ws.LoadSettings();
        Session = ws.LoadSession();
        Engine = new HttpEngine(Settings);
        history = ws.LoadHistory();
        SeedOnce();
        environments = ws.LoadEnvironments();

        sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        sessionTimer.Tick += (_, _) => {
            sessionTimer.Stop();
            SaveSession();
        };
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        toastTimer.Tick += (_, _) => {
            toastTimer.Stop();
            ToastVisible = false;
        };

        ApplyTheme();
        RebuildEnvOptions(Session.Environment);
        ReloadTree();
        RebuildHistory();
        RestoreTabs();
    }

    public bool HasTabs => Tabs.Count > 0;
    public bool NoTabs => Tabs.Count == 0;
    public bool HasModal => Modal != null;
    public bool ShowCollections => SidebarMode == SidebarMode.Collections;
    public bool ShowHistory => SidebarMode == SidebarMode.History;
    public bool NoCollections => tree.Count == 0 && Filter.Length == 0;
    public bool NoHistory => history.Count == 0;
    public bool NoMatches => tree.Count > 0 && Rows.Count == 0;
    public string EnvironmentLabel => SelectedEnv?.Spec?.Name ?? "no environment";

    void SeedOnce() {
        if(Settings.Seeded) {
            return;
        }

        Settings.Seeded = true;
        ws.SaveSettings(Settings);
        if(ws.LoadTree().Count > 0) {
            return;
        }

        ws.SeedExamples();
        Session.Environment ??= "httpbin";
    }

    void RestoreTabs() {
        foreach(var t in Session.Tabs) {
            var tab = new RequestTab(this, t.Path != null && !t.Dirty ? ws.LoadRequest(t.Path) ?? t.Request : t.Request, t.Path);
            if(t.Dirty) {
                tab.MarkDirtyFrom(t.Path == null ? null : ws.LoadRequest(t.Path));
            }

            Tabs.Add(tab);
        }

        if(Tabs.Count > 0) {
            ActiveTab = Tabs[Math.Clamp(Session.Active, 0, Tabs.Count - 1)];
        }

        OnTabsChanged();
    }

    void OnTabsChanged() {
        OnPropertyChanged(nameof(HasTabs));
        OnPropertyChanged(nameof(NoTabs));
        SaveSessionSoon();
    }

    partial void OnActiveTabChanged(RequestTab? oldValue, RequestTab? newValue) {
        if(oldValue != null) {
            oldValue.IsActive = false;
        }

        if(newValue != null) {
            newValue.IsActive = true;
        }

        MarkActiveRow();
        SaveSessionSoon();
    }

    partial void OnSidebarModeChanged(SidebarMode value) {
        OnPropertyChanged(nameof(ShowCollections));
        OnPropertyChanged(nameof(ShowHistory));
    }

    partial void OnFilterChanged(string value) {
        RebuildRows();
        RebuildHistory();
    }

    partial void OnModalChanged(ModalBase? value) => OnPropertyChanged(nameof(HasModal));

    partial void OnSelectedEnvChanged(EnvOption? value) {
        Vars = Variables.FromEnvironment(value?.Spec);
        foreach(var t in Tabs) {
            t.UpdateWarning();
        }

        SaveSessionSoon();
    }

    public void Toast(string text) {
        ToastText = text;
        ToastVisible = true;
        toastTimer.Stop();
        toastTimer.Start();
    }

    public void SaveSessionSoon() {
        sessionTimer.Stop();
        sessionTimer.Start();
    }

    public void SaveSession() {
        Session.Tabs = Tabs.Select(t => new SessionTab { Path = t.Path, Request = t.ToSpec(), Dirty = t.Dirty }).ToList();
        Session.Active = ActiveTab == null ? 0 : Tabs.IndexOf(ActiveTab);
        Session.Environment = SelectedEnv?.Spec?.Name;
        Session.Expanded = expanded.Select(e => Path.GetRelativePath(ws.CollectionsDir, e)).Order().ToList();
        Host?.CaptureLayout(Session);
        ws.SaveSession(Session);
    }

    public async Task Shutdown() {
        SaveSession();
        foreach(var t in Tabs) {
            await t.CloseSocket();
        }
    }

    void ApplyTheme() {
        if(Application.Current == null) {
            return;
        }

        Application.Current.RequestedThemeVariant = Settings.Theme == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    void RebuildEnvOptions(string? select) {
        EnvOptions.Clear();
        EnvOptions.Add(new EnvOption { Name = "No environment" });
        foreach(var e in environments) {
            EnvOptions.Add(new EnvOption { Name = e.Name, Spec = e });
        }

        SelectedEnv = EnvOptions.FirstOrDefault(o => o.Spec?.Name == select) ?? EnvOptions[0];
    }

    void ReloadTree() {
        tree = ws.LoadTree();
        if(expanded.Count == 0) {
            RestoreExpanded();
        }

        RebuildRows();
        OnPropertyChanged(nameof(NoCollections));
    }

    void RestoreExpanded() {
        if(Session.Expanded == null) {
            expanded.UnionWith(tree.Select(t => t.Path));
            return;
        }

        expanded.UnionWith(Session.Expanded.Select(e => Path.Combine(ws.CollectionsDir, e)));
    }

    void RebuildRows() {
        Rows.Clear();
        var q = Filter.Trim();
        foreach(var root in tree) {
            AddRows(root, 0, q);
        }

        MarkActiveRow();
        OnPropertyChanged(nameof(NoMatches));
    }

    void AddRows(TreeNode node, int depth, string q) {
        if(q.Length > 0 && !Matches(node, q)) {
            return;
        }

        var open = q.Length > 0 || expanded.Contains(node.Path);
        Rows.Add(new SidebarRow(this, node, depth, open));
        if(!node.IsFolder || !open) {
            return;
        }

        foreach(var child in node.Children) {
            AddRows(child, depth + 1, q);
        }
    }

    static bool Matches(TreeNode node, string q) {
        if(node.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        if(node.Request != null && node.Request.Url.Contains(q, StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        return node.Children.Any(c => Matches(c, q));
    }

    void MarkActiveRow() {
        foreach(var r in Rows) {
            r.IsActive = r.IsRequest && ActiveTab?.Path == r.Node.Path;
        }
    }

    void RebuildHistory() {
        HistoryGroups.Clear();
        var q = Filter.Trim();
        var rows = history
            .Where(h => q.Length == 0 || h.Request.Url.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(h => new HistoryRow(this, h))
            .GroupBy(r => r.Day);

        foreach(var g in rows) {
            HistoryGroups.Add(new HistoryGroup { Day = g.Key, Items = g.ToList() });
        }

        Recent.Clear();
        var recent = history.DistinctBy(h => h.Request.Method + " " + h.Request.Url).Take(7);
        foreach(var h in recent) {
            Recent.Add(new HistoryRow(this, h));
        }

        OnPropertyChanged(nameof(NoHistory));
    }

    public void AddHistory(RequestSpec spec, int status, TimeSpan elapsed) {
        history.Insert(0, new HistoryEntry { At = DateTime.UtcNow, Status = status, Millis = (long)elapsed.TotalMilliseconds, Request = spec.Clone() });
        if(history.Count > Settings.HistoryLimit) {
            history.RemoveRange(Settings.HistoryLimit, history.Count - Settings.HistoryLimit);
        }

        PersistHistory();
    }

    void PersistHistory() {
        ws.SaveHistory(history);
        RebuildHistory();
    }

    public void OpenHistory(HistoryRow row) {
        OpenTab(row.Entry.Request.Clone(), null);
    }

    public void RemoveHistory(HistoryRow row) {
        history.Remove(row.Entry);
        PersistHistory();
    }

    [RelayCommand]
    async Task ClearHistory() {
        var ok = await Ask(new ConfirmModal { Title = "Clear history", Message = $"Remove all {history.Count} requests from history?", OkLabel = "Clear history", Danger = true });
        if(!ok) {
            return;
        }

        history.Clear();
        PersistHistory();
    }

    RequestTab OpenTab(RequestSpec spec, string? path) {
        var existing = path == null ? null : Tabs.FirstOrDefault(t => t.Path == path);
        if(existing != null) {
            ActiveTab = existing;
            return existing;
        }

        var tab = new RequestTab(this, spec, path);
        var idx = ActiveTab == null ? Tabs.Count : Tabs.IndexOf(ActiveTab) + 1;
        Tabs.Insert(idx, tab);
        ActiveTab = tab;
        OnTabsChanged();

        return tab;
    }

    public void CloseTab(RequestTab tab) => CloseTabs([tab]);

    public async void CloseTabs(List<RequestTab> tabs) {
        var dirty = tabs.Where(t => t.Dirty).ToList();
        if(dirty.Count > 0 && !await Ask(UnsavedPrompt(dirty, tabs.Count))) {
            return;
        }

        foreach(var tab in tabs) {
            await RemoveTab(tab);
        }

        OnTabsChanged();
    }

    static ConfirmModal UnsavedPrompt(List<RequestTab> dirty, int total) {
        var msg = total == 1
            ? $"Close \"{dirty[0].DisplayName}\" without saving?"
            : $"Close {total} tabs? {dirty.Count} {(dirty.Count == 1 ? "has" : "have")} unsaved changes.";

        return new ConfirmModal { Title = "Unsaved changes", Message = msg, OkLabel = "Close without saving", Danger = true };
    }

    async Task RemoveTab(RequestTab tab) {
        await tab.CloseSocket();
        var idx = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if(ActiveTab == tab) {
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(idx, Tabs.Count - 1)];
        }
    }

    public void DuplicateTab(RequestTab tab) {
        var spec = tab.ToSpec();
        spec.Name = tab.DisplayName + " copy";
        ActiveTab = tab;
        OpenTab(spec, null).MarkDirtyFrom(null);
    }

    public void RememberWrap(bool wrap) {
        Settings.WrapResponse = wrap;
        ws.SaveSettings(Settings);
    }

    [RelayCommand]
    void NewRequest() {
        OpenTab(new RequestSpec(), null);
        Host?.FocusUrl();
    }

    [RelayCommand]
    void NewWebSocket() {
        OpenTab(new RequestSpec { Kind = RequestKind.WebSocket, Name = "Untitled", Url = "wss://" }, null);
        Host?.FocusUrl();
    }

    [RelayCommand]
    void CloseActive() {
        if(ActiveTab != null) {
            CloseTab(ActiveTab);
        }
    }

    [RelayCommand]
    void NextTab() => CycleTab(1);

    [RelayCommand]
    void PrevTab() => CycleTab(-1);

    void CycleTab(int dir) {
        if(Tabs.Count < 2 || ActiveTab == null) {
            return;
        }

        var idx = (Tabs.IndexOf(ActiveTab) + dir + Tabs.Count) % Tabs.Count;
        ActiveTab = Tabs[idx];
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task SendActive() {
        if(ActiveTab == null) {
            return;
        }

        var tab = ActiveTab;
        if(tab.IsWs && tab.WsConnected && tab.Section == RequestSection.Message) {
            await tab.SendWsCommand.ExecuteAsync(null);
            return;
        }

        await tab.SendCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    async Task Save() {
        var tab = ActiveTab;
        if(tab == null) {
            return;
        }

        if(tab.Path != null && File.Exists(tab.Path)) {
            ws.SaveRequest(tab.Path, tab.ToSpec());
            tab.MarkSaved(tab.Path);
            ReloadTree();

            return;
        }

        await SaveAs(tab);
    }

    async Task SaveAs(RequestTab tab) {
        var folders = FolderOptions();
        var preferred = Rows.FirstOrDefault(r => r.IsActive)?.Node.Path;
        var modal = new SaveModal {
            Title = "Save request",
            OkLabel = "Save",
            Name = tab.DisplayName,
            Folders = folders,
            Folder = folders.FirstOrDefault(f => f.Path == preferred) ?? folders.FirstOrDefault(),
            Collection = "My collection"
        };

        if(!await Ask(modal)) {
            return;
        }

        var dir = modal.Folder?.Path ?? ws.CreateCollection(modal.Collection.Trim().Length > 0 ? modal.Collection : "My collection");
        expanded.Add(dir);
        tab.Name = modal.Name.Trim();
        var file = ws.CreateRequest(dir, tab.ToSpec());
        tab.MarkSaved(file);
        ReloadTree();
        Toast("Saved");
    }

    List<FolderOption> FolderOptions() {
        var ret = new List<FolderOption>();
        foreach(var root in tree) {
            CollectFolders(root, "", ret);
        }

        return ret;
    }

    static void CollectFolders(TreeNode node, string prefix, List<FolderOption> ret) {
        var label = prefix.Length == 0 ? node.Name : prefix + " / " + node.Name;
        ret.Add(new FolderOption { Label = label, Path = node.Path });
        foreach(var child in node.Children.Where(c => c.IsFolder)) {
            CollectFolders(child, label, ret);
        }
    }

    // TODO: drag and drop to move requests between folders
    public void ActivateRow(SidebarRow row) {
        if(row.IsRequest) {
            var spec = ws.LoadRequest(row.Node.Path) ?? row.Node.Request!;
            OpenTab(spec, row.Node.Path);

            return;
        }

        if(!expanded.Remove(row.Node.Path)) {
            expanded.Add(row.Node.Path);
        }

        RebuildRows();
        SaveSessionSoon();
    }

    string FolderOf(SidebarRow row) => row.IsFolder ? row.Node.Path : Path.GetDirectoryName(row.Node.Path)!;

    public async Task NewRequestIn(SidebarRow row) {
        var name = await AskName("New request", "Request name", "");
        if(name == null) {
            return;
        }

        var dir = FolderOf(row);
        expanded.Add(dir);
        var file = ws.CreateRequest(dir, new RequestSpec { Name = name });
        ReloadTree();
        OpenTab(ws.LoadRequest(file)!, file);
        Host?.FocusUrl();
    }

    public async Task NewFolderIn(SidebarRow row) {
        var name = await AskName("New folder", "Folder name", "");
        if(name == null) {
            return;
        }

        var dir = FolderOf(row);
        expanded.Add(dir);
        expanded.Add(ws.CreateFolder(dir, name));
        ReloadTree();
    }

    [RelayCommand]
    async Task NewCollection() {
        var name = await AskName("New collection", "Collection name", "");
        if(name == null) {
            return;
        }

        expanded.Add(ws.CreateCollection(name));
        SidebarMode = SidebarMode.Collections;
        ReloadTree();
    }

    public async Task RenameRow(SidebarRow row) {
        var name = await AskName("Rename", "New name", row.Name);
        if(name == null || name == row.Name) {
            return;
        }

        var old = row.Node.Path;
        var target = ws.Rename(old, name);
        RepointTabs(old, target, row.IsFolder);
        RepointExpanded(old, target);

        foreach(var t in Tabs.Where(t => t.Path == target)) {
            t.Name = name;
            t.MarkDirtyFrom(ws.LoadRequest(target));
        }

        ReloadTree();
    }

    void RepointTabs(string oldPath, string newPath, bool folder) {
        foreach(var t in Tabs.Where(t => t.Path != null)) {
            if(t.Path == oldPath) {
                t.Path = newPath;
                continue;
            }

            if(folder && t.Path!.StartsWith(oldPath + Path.DirectorySeparatorChar)) {
                t.Path = newPath + t.Path[oldPath.Length..];
            }
        }
    }

    void RepointExpanded(string oldPath, string newPath) {
        var hits = expanded.Where(e => e == oldPath || e.StartsWith(oldPath + Path.DirectorySeparatorChar)).ToList();
        foreach(var e in hits) {
            expanded.Remove(e);
            expanded.Add(newPath + e[oldPath.Length..]);
        }
    }

    public SidebarRow? DropTarget(SidebarRow src, SidebarRow? over) {
        if(over == null || src == over || src.IsCollection) {
            return null;
        }

        var folder = FolderOf(over);
        var inside = src.IsFolder && (folder == src.Node.Path || folder.StartsWith(src.Node.Path + Path.DirectorySeparatorChar));
        if(inside || folder == Path.GetDirectoryName(src.Node.Path)) {
            return null;
        }

        return Rows.FirstOrDefault(r => r.Node.Path == folder);
    }

    public void MoveRow(SidebarRow src, SidebarRow folder) {
        var old = src.Node.Path;
        var moved = ws.Move(old, folder.Node.Path);
        RepointTabs(old, moved, src.IsFolder);
        RepointExpanded(old, moved);
        expanded.Add(folder.Node.Path);
        ReloadTree();
        Toast($"Moved to {folder.Name}");
    }

    public async Task ExportRow(SidebarRow row) {
        if(Host == null || !row.IsFolder) {
            return;
        }

        var node = ws.LoadFolder(row.Node.Path);
        var file = await Host.PickSavePath("Export to Postman", Paths.SafeName(row.Name) + ".postman_collection.json");
        if(file == null) {
            return;
        }

        await File.WriteAllTextAsync(file, PostmanExport.Collection(node));
        var skipped = PostmanExport.Skipped(node);
        Toast(skipped == 0 ? "Exported " + Path.GetFileName(file) : $"Exported, skipped {skipped} WebSocket request{(skipped == 1 ? "" : "s")}");
    }

    async Task ExportEnvironment(EnvironmentSpec env) {
        if(Host == null) {
            return;
        }

        var file = await Host.PickSavePath("Export environment", Paths.SafeName(env.Name) + ".postman_environment.json");
        if(file == null) {
            return;
        }

        await File.WriteAllTextAsync(file, PostmanExport.Environment(env));
        Toast("Exported " + Path.GetFileName(file));
    }

    public async Task RunRow(SidebarRow row) {
        var node = row.IsFolder ? ws.LoadFolder(row.Node.Path) : row.Node;
        var items = Flatten(node).Select(n => new RunItem { Name = n.Name, Path = n.Path, Spec = n.Request! }).ToList();
        if(items.Count == 0) {
            Toast("Nothing to run in " + row.Name);
            return;
        }

        var where = SelectedEnv?.Spec == null ? "no environment" : SelectedEnv.Spec.Name;
        var modal = new RunnerModal(items, (spec, ct) => Engine.Send(spec, Vars, ct)) {
            Title = $"Run {row.Name}",
            OkLabel = "Close",
            Message = $"{items.Count} request{(items.Count == 1 ? "" : "s")} in order, using {where}",
            Open = it => {
                Modal?.Cancel();
                OpenTab(ws.LoadRequest(it.Path) ?? it.Spec, it.Path);
            }
        };

        _ = modal.RunCommand.ExecuteAsync(null);
        await Ask(modal);
        modal.Stop();
    }

    static IEnumerable<TreeNode> Flatten(TreeNode node) {
        if(!node.IsFolder) {
            return node.Request == null ? [] : [node];
        }

        return node.Children.SelectMany(Flatten);
    }

    public void DuplicateRow(SidebarRow row) {
        if(row.IsFolder) {
            return;
        }

        var file = ws.Duplicate(row.Node.Path);
        ReloadTree();
        OpenTab(ws.LoadRequest(file)!, file);
    }

    public async Task DeleteRow(SidebarRow row) {
        var what = row.IsCollection ? "collection" : row.IsFolder ? "folder" : "request";
        var msg = row.IsFolder ? $"Delete the {what} \"{row.Name}\" and everything in it?" : $"Delete \"{row.Name}\"?";
        if(!await Ask(new ConfirmModal { Title = "Delete " + what, Message = msg, OkLabel = "Delete", Danger = true })) {
            return;
        }

        ws.Delete(row.Node.Path);
        foreach(var t in Tabs.Where(t => t.Path != null && (t.Path == row.Node.Path || t.Path.StartsWith(row.Node.Path + Path.DirectorySeparatorChar)))) {
            t.Path = null;
            t.MarkDirtyFrom(null);
        }

        ReloadTree();
    }

    [RelayCommand]
    async Task Import() {
        var modal = new ImportModal(() => Host?.PickOpenText("Import") ?? Task.FromResult<string?>(null)) {
            Title = "Import",
            OkLabel = "Import"
        };

        while(await Ask(modal, keepOpen: true)) {
            var err = RunImport(modal.Text.Trim());
            if(err == null) {
                Modal = null;
                return;
            }

            modal.Error = err;
            modal.Reset();
        }
    }

    string? RunImport(string text) {
        if(Curl.LooksLikeCurl(text)) {
            OpenTab(Curl.Parse(text), null);
            Toast("Opened curl command in a new tab");

            return null;
        }

        try {
            return ImportJson(text);
        } catch(Exception e) when (e is System.Text.Json.JsonException or FormatException or InvalidOperationException) {
            return "Couldn't read that: " + e.Message;
        }
    }

    string? ImportJson(string text) {
        if(text.Contains("_postman_variable_scope") || (text.Contains("\"values\"") && !text.Contains("\"item\""))) {
            var env = PostmanImport.ParseEnvironment(text);
            environments.RemoveAll(e => e.Name == env.Name);
            environments.Add(env);
            ws.SaveEnvironments(environments);
            RebuildEnvOptions(env.Name);
            Toast($"Imported environment \"{env.Name}\"");

            return null;
        }

        if(!PostmanImport.LooksLikePostman(text)) {
            return "That isn't a curl command or a Postman collection (v2.1)";
        }

        var col = PostmanImport.ParseCollection(text);
        expanded.Add(ws.Import(col));
        SidebarMode = SidebarMode.Collections;
        ReloadTree();
        Toast($"Imported \"{col.Name}\"");

        return null;
    }

    [RelayCommand]
    async Task ManageEnvironments() {
        var modal = new EnvironmentsModal(environments, SelectedEnv?.Spec?.Name) { Title = "Environments", OkLabel = "Save", Export = ExportEnvironment };
        if(!await Ask(modal)) {
            return;
        }

        var current = modal.Selected?.Name ?? SelectedEnv?.Spec?.Name;
        environments = modal.Items.Select(i => i.ToSpec()).ToList();
        ws.SaveEnvironments(environments);
        RebuildEnvOptions(SelectedEnv?.Spec == null ? null : current);
    }

    [RelayCommand]
    async Task OpenSettings() {
        var modal = new SettingsModal(Settings) {
            Title = "Settings",
            OkLabel = "Save",
            DataFolder = ws.Root,
            ClearCookies = WipeCookies,
            ClearHistory = () => {
                history.Clear();
                PersistHistory();
                Toast("History cleared");
            }
        };

        if(!await Ask(modal)) {
            return;
        }

        modal.ApplyTo(Settings);
        ws.SaveSettings(Settings);
        Engine.Apply(Settings);
        ApplyTheme();
    }

    void WipeCookies() {
        foreach(System.Net.Cookie c in Engine.Cookies.GetAllCookies()) {
            c.Expired = true;
        }

        Toast("Cookies cleared");
    }

    [RelayCommand]
    void ToggleTheme() {
        Settings.Theme = Settings.Theme == "light" ? "dark" : "light";
        ws.SaveSettings(Settings);
        ApplyTheme();
    }

    [RelayCommand]
    async Task ShowCode() {
        if(ActiveTab == null) {
            return;
        }

        var spec = ActiveTab.ToSpec();
        var vars = Vars;
        var modal = new CodeModal(l => CodeGen.Generate(l, spec, vars), Settings.CodeLang, CopyText) {
            Title = "Code",
            OkLabel = "Done",
            Remember = l => {
                Settings.CodeLang = l;
                ws.SaveSettings(Settings);
            }
        };

        await Ask(modal);
    }

    [RelayCommand]
    async Task CopyResponse() {
        if(ActiveTab?.Response == null) {
            return;
        }

        await CopyText(ActiveTab.Response.BodyText);
    }

    [RelayCommand]
    async Task SaveResponse() {
        var res = ActiveTab?.Response;
        if(res == null || Host == null) {
            return;
        }

        var file = await Host.PickSavePath("Save response", "response" + Mime.Extension(res.Data.ContentType));
        if(file == null) {
            return;
        }

        await File.WriteAllBytesAsync(file, res.Data.Body);
        Toast("Saved to " + Path.GetFileName(file));
    }

    async Task CopyText(string text) {
        if(Host == null) {
            return;
        }

        await Host.CopyText(text);
        Toast("Copied");
    }

    [RelayCommand]
    void CloseModal() => Modal?.Cancel();

    async Task<bool> Ask(ModalBase m, bool keepOpen = false) {
        Modal = m;
        var ret = await m.Result;
        if(!ret || !keepOpen) {
            Modal = null;
        }

        return ret;
    }

    async Task<string?> AskName(string title, string placeholder, string current) {
        var m = new PromptModal { Title = title, Placeholder = placeholder, Text = current, OkLabel = current.Length > 0 ? "Rename" : "Create" };
        if(!await Ask(m)) {
            return null;
        }

        return m.Text.Trim();
    }
}
