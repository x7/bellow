using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Bellow.Core;
using Bellow.ViewModels;
using Bellow.Views;

namespace Bellow;

public partial class App : Application {
    public override void Initialize() {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted() {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel(new Workspace()) };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
