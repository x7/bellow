using Avalonia;
using Avalonia.Controls;

namespace Bellow.Controls;

public class Tint {
    public static readonly AttachedProperty<string?> MethodProperty =
        AvaloniaProperty.RegisterAttached<Tint, Control, string?>("Method");

    public static readonly AttachedProperty<int> StatusProperty =
        AvaloniaProperty.RegisterAttached<Tint, Control, int>("Status", -1);

    static readonly string[] MethodClasses = ["m-get", "m-post", "m-put", "m-patch", "m-delete", "m-ws"];
    static readonly string[] StatusClasses = ["s-ok", "s-warn", "s-err"];

    static Tint() {
        MethodProperty.Changed.AddClassHandler<Control>((c, e) => Swap(c, MethodClasses, MethodClass(e.NewValue as string)));
        StatusProperty.Changed.AddClassHandler<Control>((c, e) => Swap(c, StatusClasses, StatusClass(e.NewValue is int n ? n : -1)));
    }

    public static string? GetMethod(Control c) => c.GetValue(MethodProperty);
    public static void SetMethod(Control c, string? v) => c.SetValue(MethodProperty, v);
    public static int GetStatus(Control c) => c.GetValue(StatusProperty);
    public static void SetStatus(Control c, int v) => c.SetValue(StatusProperty, v);

    static string? MethodClass(string? method) {
        return method?.ToUpperInvariant() switch {
            "GET" => "m-get",
            "POST" => "m-post",
            "PUT" => "m-put",
            "PATCH" => "m-patch",
            "DELETE" => "m-delete",
            "WS" => "m-ws",
            _ => null
        };
    }

    static string? StatusClass(int code) {
        if(code < 0) {
            return null;
        }

        if(code >= 200 && code < 300 || code == 101) {
            return "s-ok";
        }

        return code >= 300 && code < 400 ? "s-warn" : "s-err";
    }

    static void Swap(Control c, string[] all, string? next) {
        foreach(var cls in all) {
            c.Classes.Remove(cls);
        }

        if(next != null) {
            c.Classes.Add(next);
        }
    }
}
