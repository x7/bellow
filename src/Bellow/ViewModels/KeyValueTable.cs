using System.Collections.ObjectModel;
using System.ComponentModel;
using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bellow.ViewModels;

public partial class KeyValueRow : ObservableObject {
    readonly KeyValueTable table;

    [ObservableProperty] string key = "";
    [ObservableProperty] string value = "";
    [ObservableProperty] bool enabled = true;
    [ObservableProperty] bool isFile;
    [ObservableProperty] bool isPlaceholder;

    public KeyValueRow(KeyValueTable table) {
        this.table = table;
    }

    public bool AllowFiles => table.AllowFiles;
    public string KeyHint => table.KeyHint;
    public string ValueHint => IsFile ? "Path to file" : table.ValueHint;

    partial void OnIsFileChanged(bool value) => OnPropertyChanged(nameof(ValueHint));

    [RelayCommand]
    void Remove() => table.Remove(this);

    public KeyValue ToModel() => new(Key, Value, Enabled) { IsFile = IsFile };
}

public class KeyValueTable {
    bool loading;

    public ObservableCollection<KeyValueRow> Rows { get; } = [];
    public bool AllowFiles { get; init; }
    public string KeyHint { get; init; } = "Key";
    public string ValueHint { get; init; } = "Value";

    public event Action? Changed;

    public KeyValueTable() {
        AddPlaceholder();
    }

    public int ActiveCount => Rows.Count(r => !r.IsPlaceholder && r.Enabled && r.Key.Length > 0);

    public void Load(IEnumerable<KeyValue> items) {
        loading = true;
        foreach(var r in Rows) {
            r.PropertyChanged -= OnRowChanged;
        }

        Rows.Clear();
        foreach(var kv in items) {
            Rows.Add(Attach(new KeyValueRow(this) { Key = kv.Key, Value = kv.Value, Enabled = kv.Enabled, IsFile = kv.IsFile }));
        }

        AddPlaceholder();
        loading = false;
    }

    public List<KeyValue> ToList() {
        return Rows.Where(r => !r.IsPlaceholder).Select(r => r.ToModel()).ToList();
    }

    public void Remove(KeyValueRow row) {
        if(row.IsPlaceholder) {
            return;
        }

        row.PropertyChanged -= OnRowChanged;
        Rows.Remove(row);
        Changed?.Invoke();
    }

    void AddPlaceholder() {
        Rows.Add(Attach(new KeyValueRow(this) { IsPlaceholder = true }));
    }

    KeyValueRow Attach(KeyValueRow row) {
        row.PropertyChanged += OnRowChanged;

        return row;
    }

    void OnRowChanged(object? sender, PropertyChangedEventArgs e) {
        if(loading || sender is not KeyValueRow row || e.PropertyName == nameof(KeyValueRow.IsPlaceholder)) {
            return;
        }

        if(row.IsPlaceholder && (row.Key.Length > 0 || row.Value.Length > 0)) {
            row.IsPlaceholder = false;
            AddPlaceholder();
        }

        Changed?.Invoke();
    }
}
