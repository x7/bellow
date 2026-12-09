using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Search;
using System.Xml;

namespace Bellow.Controls;

public class CodeEditor : UserControl {
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<CodeEditor, string>(nameof(Text), "", defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<string> SyntaxProperty =
        AvaloniaProperty.Register<CodeEditor, string>(nameof(Syntax), "text");

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<CodeEditor, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<bool> WrapProperty =
        AvaloniaProperty.Register<CodeEditor, bool>(nameof(Wrap));

    static readonly Dictionary<string, string> Roles = new() {
        ["FieldName"] = "SynKey",
        ["String"] = "SynString",
        ["Number"] = "SynNumber",
        ["Bool"] = "SynKeyword",
        ["Null"] = "SynKeyword",
        ["Punctuation"] = "SynPunct",
        ["XmlTag"] = "SynKey",
        ["AttributeName"] = "SynNumber",
        ["AttributeValue"] = "SynString",
        ["Comment"] = "SynComment",
        ["CData"] = "SynString",
        ["DocType"] = "SynComment",
        ["XmlDeclaration"] = "SynComment",
        ["Entity"] = "SynKeyword",
        ["BrokenEntity"] = "SynKeyword"
    };

    static readonly (string Part, string Key)[] Guesses = [
        ("Comment", "SynComment"),
        ("String", "SynString"),
        ("Char", "SynString"),
        ("Number", "SynNumber"),
        ("Digit", "SynNumber"),
        ("Flag", "SynNumber"),
        ("Method", "SynKey"),
        ("Field", "SynKey"),
        ("Keyword", "SynKeyword"),
        ("TrueFalse", "SynKeyword"),
        ("Reference", "SynKeyword"),
        ("Modifier", "SynKeyword"),
        ("Statement", "SynKeyword"),
        ("Visibility", "SynKeyword"),
        ("Type", "SynKeyword")
    ];

    static readonly Dictionary<string, string> Names = new() {
        ["json"] = "Json",
        ["xml"] = "XML",
        ["python"] = "Python",
        ["javascript"] = "JavaScript",
        ["csharp"] = "C#",
        ["go"] = "Go",
        ["shell"] = "Shell",
        ["http"] = "Http",
        ["graphql"] = "GraphQL"
    };

    static CodeEditor() {
        foreach(var name in new[] { "Go", "Shell", "Http", "GraphQL" }) {
            using var stream = AssetLoader.Open(new Uri($"avares://bellow/Assets/Syntax/{name}.xshd"));
            using var reader = XmlReader.Create(stream);
            var def = HighlightingLoader.Load(reader, HighlightingManager.Instance);
            HighlightingManager.Instance.RegisterHighlighting(name, [], def);
        }
    }

    readonly TextEditor editor;
    bool pushing;

    public CodeEditor() {
        editor = new TextEditor {
            FontFamily = (FontFamily)Application.Current!.FindResource("Mono")!,
            FontSize = 12.5,
            ShowLineNumbers = true,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(4, 6, 4, 6)
        };
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.IndentationSize = 2;
        editor.Options.HighlightCurrentLine = false;
        editor.TextArea.SelectionCornerRadius = 2;
        editor.TextChanged += (_, _) => PushText();
        SearchPanel.Install(editor);
        Content = editor;

        ActualThemeVariantChanged += (_, _) => ApplyColors();
    }

    public string Text {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Syntax {
        get => GetValue(SyntaxProperty);
        set => SetValue(SyntaxProperty, value);
    }

    public bool IsReadOnly {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool Wrap {
        get => GetValue(WrapProperty);
        set => SetValue(WrapProperty, value);
    }

    public TextEditor Editor => editor;

    void PushText() {
        if(pushing) {
            return;
        }

        pushing = true;
        SetCurrentValue(TextProperty, editor.Text);
        pushing = false;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) {
        base.OnAttachedToVisualTree(e);
        ApplyColors();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if(change.Property == TextProperty && !pushing) {
            SetEditorText(change.GetNewValue<string>() ?? "");
            return;
        }

        if(change.Property == SyntaxProperty) {
            ApplyColors();
            return;
        }

        if(change.Property == IsReadOnlyProperty) {
            editor.IsReadOnly = change.GetNewValue<bool>();
        }

        if(change.Property == WrapProperty) {
            editor.WordWrap = change.GetNewValue<bool>();
        }
    }

    void SetEditorText(string value) {
        if(editor.Text == value) {
            return;
        }

        pushing = true;
        editor.Document.Text = value;
        editor.ScrollToHome();
        pushing = false;
    }

    void ApplyColors() {
        editor.Foreground = Brush("Fg");
        editor.Background = Brushes.Transparent;
        editor.LineNumbersForeground = Brush("Faint");
        editor.TextArea.SelectionBrush = new SolidColorBrush(Color("SynKey"), 0.28);
        editor.TextArea.SelectionForeground = null;
        editor.TextArea.Caret.CaretBrush = Brush("Fg");
        editor.SyntaxHighlighting = Highlighting(Syntax);
        StyleGutter();
    }

    void StyleGutter() {
        foreach(var m in editor.TextArea.LeftMargins) {
            if(m is AvaloniaEdit.Editing.LineNumberMargin num) {
                num.Margin = new Thickness(6, 0, 10, 0);
            }

            if(m is Avalonia.Controls.Shapes.Line line) {
                line.Stroke = Brush("Line");
                line.StrokeDashArray = null;
                line.Margin = new Thickness(0, 0, 8, 0);
            }
        }
    }

    IHighlightingDefinition? Highlighting(string syntax) {
        if(!Names.TryGetValue(syntax, out var name)) {
            return null;
        }

        var def = HighlightingManager.Instance.GetDefinition(name);
        foreach(var c in def.NamedHighlightingColors) {
            var key = Roles.GetValueOrDefault(c.Name) ?? Guesses.FirstOrDefault(g => c.Name.Contains(g.Part)).Key;
            c.Foreground = key == null ? null : new SimpleHighlightingBrush(Color(key));
            c.FontWeight = null;
            c.FontStyle = null;
        }

        return def;
    }

    IBrush Brush(string key) {
        if(this.TryFindResource(key, ActualThemeVariant, out var v) && v is IBrush b) {
            return b;
        }

        return Brushes.Gray;
    }

    Color Color(string key) {
        if(this.TryFindResource(key, ActualThemeVariant, out var v) && v is Color c) {
            return c;
        }

        return Colors.Gray;
    }
}
