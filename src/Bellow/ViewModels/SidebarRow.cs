using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bellow.ViewModels;

public partial class SidebarRow : ObservableObject {
    readonly MainViewModel owner;

    public TreeNode Node { get; }
    public int Depth { get; }
    public bool IsFolder => Node.IsFolder;
    public bool IsRequest => !Node.IsFolder;
    public bool IsCollection => Node.IsFolder && Depth == 0;
    public string Name => Node.Name;
    public string Method => Node.Request?.Kind == RequestKind.WebSocket ? "WS" : Node.Request?.Method ?? "";
    public double Indent => 10 + Depth * 14;
    public bool HasChildren => Node.Children.Count > 0;

    [ObservableProperty] bool isExpanded;
    [ObservableProperty] bool isActive;
    [ObservableProperty] bool isDropTarget;
    [ObservableProperty] bool isDragging;

    public SidebarRow(MainViewModel owner, TreeNode node, int depth, bool expanded) {
        this.owner = owner;
        Node = node;
        Depth = depth;
        isExpanded = expanded;
    }

    [RelayCommand]
    void Activate() => owner.ActivateRow(this);

    [RelayCommand]
    Task NewRequest() => owner.NewRequestIn(this);

    [RelayCommand]
    Task NewFolder() => owner.NewFolderIn(this);

    [RelayCommand]
    Task Rename() => owner.RenameRow(this);

    [RelayCommand]
    void Duplicate() => owner.DuplicateRow(this);

    [RelayCommand]
    Task Delete() => owner.DeleteRow(this);

    [RelayCommand]
    Task Run() => owner.RunRow(this);

    [RelayCommand]
    Task Export() => owner.ExportRow(this);
}

public partial class HistoryRow : ObservableObject {
    readonly MainViewModel owner;

    public HistoryEntry Entry { get; }
    public string Method => Entry.Request.Kind == RequestKind.WebSocket ? "WS" : Entry.Request.Method;
    public string Url => Entry.Request.Url;
    public string Status => Entry.Status == 0 ? "ERR" : Entry.Status.ToString();
    public int Code => Entry.Status;
    public string When => Entry.At.ToLocalTime().ToString("HH:mm");
    public string Day { get; }

    public HistoryRow(MainViewModel owner, HistoryEntry entry) {
        this.owner = owner;
        Entry = entry;
        Day = DayLabel(entry.At.ToLocalTime().Date);
    }

    static string DayLabel(DateTime day) {
        if(day == DateTime.Today) {
            return "Today";
        }

        if(day == DateTime.Today.AddDays(-1)) {
            return "Yesterday";
        }

        return day.ToString("ddd d MMM");
    }

    [RelayCommand]
    void Open() => owner.OpenHistory(this);

    [RelayCommand]
    void Remove() => owner.RemoveHistory(this);
}

public class HistoryGroup {
    public string Day { get; init; } = "";
    public List<HistoryRow> Items { get; init; } = [];
}
