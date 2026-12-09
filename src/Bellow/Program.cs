using Avalonia;
using Avalonia.Media;

namespace Bellow;

static class Program {
    [STAThread]
    public static void Main(string[] args) {
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new FontManagerOptions { DefaultFamilyName = "avares://bellow/Assets/Fonts#Public Sans" })
            .LogToTrace();
    }
}
