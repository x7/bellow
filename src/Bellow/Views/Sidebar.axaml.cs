using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Bellow.ViewModels;

namespace Bellow.Views;

public partial class Sidebar : UserControl {
    SidebarRow? dragRow;
    SidebarRow? target;
    Point start;
    bool dragging;

    public Sidebar() {
        InitializeComponent();
        RowsList.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, true);
        RowsList.AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, true);
        RowsList.AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, true);
        RowsList.AddHandler(PointerCaptureLostEvent, (_, _) => Reset(), RoutingStrategies.Bubble, true);
    }

    MainViewModel? Vm => DataContext as MainViewModel;

    void OnPressed(object? sender, PointerPressedEventArgs e) {
        Reset();
        if(!e.GetCurrentPoint(RowsList).Properties.IsLeftButtonPressed) {
            return;
        }

        dragRow = (e.Source as StyledElement)?.DataContext as SidebarRow;
        start = e.GetPosition(RowsList);
    }

    void OnMoved(object? sender, PointerEventArgs e) {
        if(dragRow == null || dragRow.IsCollection || Vm == null) {
            return;
        }

        var pos = e.GetPosition(RowsList);
        var delta = pos - start;
        if(!dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < 8) {
            return;
        }

        dragging = true;
        dragRow.IsDragging = true;
        var over = (RowsList.InputHitTest(pos) as StyledElement)?.DataContext as SidebarRow;
        SetTarget(Vm.DropTarget(dragRow, over));
    }

    void OnReleased(object? sender, PointerReleasedEventArgs e) {
        var src = dragRow;
        var dst = target;
        var moved = dragging;
        Reset();
        if(!moved || src == null || dst == null || Vm == null) {
            return;
        }

        Vm.MoveRow(src, dst);
    }

    void SetTarget(SidebarRow? next) {
        if(target == next) {
            return;
        }

        if(target != null) {
            target.IsDropTarget = false;
        }

        target = next;
        if(target != null) {
            target.IsDropTarget = true;
        }
    }

    void Reset() {
        SetTarget(null);
        if(dragRow != null) {
            dragRow.IsDragging = false;
        }

        dragRow = null;
        dragging = false;
    }
}
