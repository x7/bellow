using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Bellow.ViewModels;

namespace Bellow.Views;

public partial class Modals : UserControl {
    public Modals() {
        InitializeComponent();
        DataContextChanged += (_, _) => Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Loaded);
        KeyDown += OnKeyDown;
    }

    void FocusFirst() {
        var first = Body.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "First");
        if(first != null) {
            first.Focus();
            first.SelectAll();

            return;
        }

        OkButton.Focus();
    }

    void OnKeyDown(object? sender, KeyEventArgs e) {
        if(e.Key == Key.Escape && DataContext is ModalBase m) {
            m.Cancel();
            e.Handled = true;
        }
    }
}
