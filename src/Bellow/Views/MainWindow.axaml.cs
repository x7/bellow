using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Bellow.Core;
using Bellow.ViewModels;

namespace Bellow.Views;

public partial class MainWindow : Window, IUiHost {
    bool closing;

    public MainWindow() {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        TabList.AddHandler(PointerReleasedEvent, OnTabRelease, RoutingStrategies.Tunnel, true);
        TabScroll.AddHandler(PointerWheelChangedEvent, OnTabWheel, RoutingStrategies.Tunnel);
    }

    void OnTabWheel(object? sender, PointerWheelEventArgs e) {
        var max = Math.Max(0, TabScroll.Extent.Width - TabScroll.Viewport.Width);
        var step = (e.Delta.Y + e.Delta.X) * 60;
        TabScroll.Offset = new Avalonia.Vector(Math.Clamp(TabScroll.Offset.X - step, 0, max), 0);
        e.Handled = true;
    }

    void RevealActiveTab() {
        var tab = Vm?.ActiveTab;
        if(tab == null) {
            return;
        }

        TabList.ContainerFromItem(tab)?.BringIntoView();
    }

    void OnTabRelease(object? sender, PointerReleasedEventArgs e) {
        if(e.InitialPressMouseButton != MouseButton.Middle || (e.Source as Avalonia.StyledElement)?.DataContext is not RequestTab tab) {
            return;
        }

        e.Handled = true;
        Vm?.CloseTab(tab);
    }

    MainViewModel? Vm => DataContext as MainViewModel;

    protected override void OnDataContextChanged(EventArgs e) {
        base.OnDataContextChanged(e);
        if(Vm == null) {
            return;
        }

        Vm.Host = this;
        Shell.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(Vm.Session.SidebarWidth, 200, 520));
        Editor.Ratio = Vm.Session.RequestRatio;
        Vm.PropertyChanged += (_, e) => {
            if(e.PropertyName == nameof(MainViewModel.ActiveTab)) {
                Dispatcher.UIThread.Post(RevealActiveTab, DispatcherPriority.Loaded);
            }
        };
    }

    protected override async void OnClosing(WindowClosingEventArgs e) {
        base.OnClosing(e);
        if(closing || Vm == null) {
            return;
        }

        e.Cancel = true;
        closing = true;
        await Vm.Shutdown();
        Close();
    }

    void OnShortcut(object? sender, KeyEventArgs e) {
        var vm = Vm;
        if(vm == null) {
            return;
        }

        var cmd = Match(e);
        if(cmd == null) {
            return;
        }

        if(vm.HasModal && cmd != "escape") {
            return;
        }

        e.Handled = Run(vm, cmd);
    }

    static string? Match(KeyEventArgs e) {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if(!ctrl) {
            return null;
        }

        return e.Key switch {
            Key.Enter => "send",
            Key.S => "save",
            Key.N => "new",
            Key.W => "close",
            Key.L => "url",
            Key.Tab => shift ? "prev" : "next",
            Key.PageDown => "next",
            Key.PageUp => "prev",
            _ => null
        };
    }

    bool Run(MainViewModel vm, string cmd) {
        switch(cmd) {
            case "send":
                vm.SendActiveCommand.Execute(null);
                return true;
            case "save":
                vm.SaveCommand.Execute(null);
                return true;
            case "new":
                vm.NewRequestCommand.Execute(null);
                return true;
            case "close":
                vm.CloseActiveCommand.Execute(null);
                return true;
            case "url":
                FocusUrl();
                return true;
            case "next":
                vm.NextTabCommand.Execute(null);
                return true;
            case "prev":
                vm.PrevTabCommand.Execute(null);
                return true;
        }

        return false;
    }

    public void CaptureLayout(Session session) {
        session.SidebarWidth = Shell.ColumnDefinitions[0].ActualWidth;
        session.RequestRatio = Editor.Ratio;
    }

    public void FocusUrl() {
        Dispatcher.UIThread.Post(() => Editor.FocusUrl(), DispatcherPriority.Loaded);
    }

    public async Task<string?> PickOpenText(string title) {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON or text") { Patterns = ["*.json", "*.txt", "*.sh", "*"] }]
        });

        if(files.Count == 0) {
            return null;
        }

        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);

        return await reader.ReadToEndAsync();
    }

    public async Task<string?> PickSavePath(string title, string suggested) {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = title,
            SuggestedFileName = suggested,
            ShowOverwritePrompt = true
        });

        return file?.TryGetLocalPath();
    }

    public async Task CopyText(string text) {
        if(Clipboard == null) {
            return;
        }

        await Clipboard.SetTextAsync(text);
    }
}
