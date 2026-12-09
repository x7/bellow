using Avalonia.Controls;

namespace Bellow.Views;

public partial class RequestPanel : UserControl {
    double ratio = 0.45;

    public RequestPanel() {
        InitializeComponent();
    }

    public double Ratio {
        get {
            var top = Root.RowDefinitions[3].ActualHeight;
            var bottom = Root.RowDefinitions[5].ActualHeight;

            return top + bottom > 0 ? top / (top + bottom) : ratio;
        }
        set {
            ratio = Math.Clamp(double.IsFinite(value) ? value : 0.45, 0.15, 0.85);
            Root.RowDefinitions[3].Height = new GridLength(ratio, GridUnitType.Star);
            Root.RowDefinitions[5].Height = new GridLength(1 - ratio, GridUnitType.Star);
        }
    }

    public void FocusUrl() {
        UrlBox.Focus();
        UrlBox.SelectAll();
    }
}
