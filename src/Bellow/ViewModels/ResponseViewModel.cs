using Avalonia.Media.Imaging;
using Bellow.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Bellow.ViewModels;

public enum BodyView { Pretty, Raw }

public enum ResponseSection { Body, Headers, Request }

public partial class ResponseViewModel : ObservableObject {
    const int PrettyLimit = 4 * 1024 * 1024;

    public ResponseData Data { get; }
    public BodyFormat Format { get; }
    public string Pretty { get; }
    public string Raw { get; }
    public Bitmap? Image { get; private set; }

    readonly Action<bool>? rememberWrap;
    string? filtered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BodyText), nameof(Syntax))]
    BodyView view = BodyView.Pretty;

    [ObservableProperty] ResponseSection section = ResponseSection.Body;
    [ObservableProperty] bool wrap;
    [ObservableProperty] string filter = "";
    [ObservableProperty] string filterError = "";

    ResponseViewModel(ResponseData data, BodyFormat format, string pretty, string raw, bool wrap, Action<bool>? rememberWrap) {
        Data = data;
        Format = format;
        Pretty = pretty;
        Raw = raw;
        this.wrap = wrap;
        this.rememberWrap = rememberWrap;
    }

    public static async Task<ResponseViewModel> Build(ResponseData data, bool wrap = false, Action<bool>? rememberWrap = null) {
        var fmt = data.Ok ? Core.Format.Detect(data.ContentType, data.Body) : BodyFormat.Text;
        var (pretty, raw) = await Task.Run(() => Render(data, fmt));
        var ret = new ResponseViewModel(data, fmt, pretty, raw, wrap, rememberWrap);
        if(fmt == BodyFormat.Image) {
            ret.Image = TryBitmap(data.Body);
        }

        return ret;
    }

    static (string Pretty, string Raw) Render(ResponseData data, BodyFormat fmt) {
        if(fmt == BodyFormat.Binary || fmt == BodyFormat.Image) {
            var hex = Core.Format.HexDump(data.Body);
            return (hex, hex);
        }

        var raw = Core.Format.Decode(data.Body, data.ContentType);
        if(raw.Length > PrettyLimit) {
            return (raw, raw);
        }

        return (Core.Format.Pretty(raw, fmt), raw);
    }

    static Bitmap? TryBitmap(byte[] body) {
        try {
            using var ms = new MemoryStream(body);

            return new Bitmap(ms);
        } catch(Exception) {
            return null;
        }
    }

    public bool Ok => Data.Ok;
    public bool Failed => !Data.Ok;
    public string? Error => Data.Error;
    public int Status => Data.Status;
    public string StatusLine => $"{Data.Status} {Data.Reason}".Trim();
    public string Time => Units.Millis(Data.Total);
    public string Size => Units.Bytes(Data.Body.LongLength);
    public string TimingTip => $"Waiting for server  {Units.Millis(Data.Waiting)}\nDownload  {Units.Millis(Data.Download)}\nTotal  {Units.Millis(Data.Total)}";
    public string SizeTip => $"Body  {Units.Bytes(Data.Body.LongLength)}\nHeaders  {Units.Bytes(Data.HeaderBytes)}";
    public List<KeyValue> Headers => Data.Headers;
    public List<KeyValue> SentHeaders => Data.SentHeaders;
    public string HeadersLabel => $"Headers {Data.Headers.Count}";
    public string RequestLine => $"{Data.Method} {Data.Url}";
    public string Version => Data.Version;

    public bool IsImage => Image != null;
    public bool IsText => !IsImage;
    public bool IsEmpty => Data.Ok && Data.Body.Length == 0;
    public bool CanPretty => Format == BodyFormat.Json || Format == BodyFormat.Xml;

    public string BodyText => filtered ?? (View == BodyView.Pretty ? Pretty : Raw);
    public bool CanFilter => Format == BodyFormat.Json;
    public bool HasFilterError => FilterError.Length > 0;

    partial void OnWrapChanged(bool value) => rememberWrap?.Invoke(value);

    partial void OnFilterErrorChanged(string value) => OnPropertyChanged(nameof(HasFilterError));

    partial void OnFilterChanged(string value) {
        var q = value.Trim();
        var (res, err) = q.Length == 0 || q == "$" ? (null, null) : JsonQuery.Run(Raw, q);
        filtered = res;
        FilterError = err ?? "";
        OnPropertyChanged(nameof(BodyText));
    }

    public string Syntax => Format switch {
        BodyFormat.Json => "json",
        BodyFormat.Xml or BodyFormat.Html => "xml",
        _ => "text"
    };
}
