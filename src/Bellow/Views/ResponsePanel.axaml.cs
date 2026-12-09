using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using Bellow.ViewModels;

namespace Bellow.Views;

public partial class ResponsePanel : UserControl {
    RequestTab? tab;

    public ResponsePanel() {
        InitializeComponent();
        DataContextChanged += (_, _) => Watch(DataContext as RequestTab);
    }

    void Watch(RequestTab? next) {
        if(tab != null) {
            tab.WsLog.CollectionChanged -= OnLog;
        }

        tab = next;
        if(tab != null) {
            tab.WsLog.CollectionChanged += OnLog;
        }
    }

    void OnLog(object? sender, NotifyCollectionChangedEventArgs e) {
        Dispatcher.UIThread.Post(() => WsScroll.ScrollToEnd(), DispatcherPriority.Background);
    }
}
