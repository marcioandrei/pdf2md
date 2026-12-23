using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PDF2MD.Core.Conversion;

public sealed class OcrLanguageInfo
{
    public string Tag { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public override string ToString() => $"{DisplayName} ({Tag})";
}

public sealed class OcrWordBox
{
    public string Text { get; init; } = string.Empty;
    public double Left { get; init; }
    public double Top { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

/// <summary>
/// Renders PDF pages via Windows.Data.Pdf and runs OCR via Windows.Media.Ocr.
/// Caches at most ONE rendered page bitmap at a time so multi-image pages only invoke Direct2D once
/// and unmanaged memory stays bounded even on 500+ page textbooks.
/// </summary>
public sealed class PageRenderer : IDisposable
{
    private const uint MaxRenderDimension = 2200;

    private PdfDocument? _pdfDoc;
    private readonly string _pdfPath;
    private readonly string? _password;

    // Single-page render cache (disposed as soon as page changes or ReleaseCurrentPage is called)
    private int _cachedPageNum = -1;
    private byte[]? _cachedPagePngBytes;
    private uint _cachedWidth;
    private uint _cachedHeight;

    public PageRenderer(string pdfPath, string? password = null)
    {
        _pdfPath = pdfPath;
        _password = password;
    }

    public static List<OcrLanguageInfo> GetInstalledOcrLanguages()
    {
        var list = new List<OcrLanguageInfo>();
        try
        {
            foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
            {
                list.Add(new OcrLanguageInfo
                {
                    Tag = lang.LanguageTag,
                    DisplayName = lang.DisplayName
                });
            }
        }
        catch { }

        if (list.Count == 0)
            list.Add(new OcrLanguageInfo { Tag = "pt-BR", DisplayName = "Português (Brasil)" });
        return list;
    }

    public void ReleaseCurrentPage()
    {
        _cachedPageNum = -1;
        _cachedPagePngBytes = null;
        _cachedWidth = 0;
        _cachedHeight = 0;
    }

    private async Task<PdfDocument?> EnsureLoadedAsync(CancellationToken ct)
    {
        if (_pdfDoc != null) return _pdfDoc;
        ct.ThrowIfCancellationRequested();
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(_pdfPath));
        _pdfDoc = string.IsNullOrEmpty(_password)
            ? await PdfDocument.LoadFromFileAsync(file)
            : await PdfDocument.LoadFromFileAsync(file, _password);
        return _pdfDoc;
    }

    private async Task<bool> EnsurePageRenderedAsync(int pageNumber1Based, double dpi, CancellationToken ct)
    {
        if (_cachedPageNum == pageNumber1Based && _cachedPagePngBytes != null)
            return true;

        ReleaseCurrentPage();

        var doc = await EnsureLoadedAsync(ct);
        if (doc == null || pageNumber1Based < 1 || pageNumber1Based > doc.PageCount)
            return false;

        using var page = doc.GetPage((uint)(pageNumber1Based - 1));
        var scale = dpi / 72.0;
        double rawW = page.Size.Width * scale;
        double rawH = page.Size.Height * scale;

        // Clamp dimensions to prevent Direct2D E_OUTOFMEMORY on oversized pages
        double clamp = 1.0;
        if (rawW > MaxRenderDimension) clamp = Math.Min(clamp, MaxRenderDimension / rawW);
        if (rawH > MaxRenderDimension) clamp = Math.Min(clamp, MaxRenderDimension / rawH);

        uint destW = (uint)Math.Max(1, Math.Round(rawW * clamp));
        uint destH = (uint)Math.Max(1, Math.Round(rawH * clamp));

        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
        {
            DestinationWidth = destW,
            DestinationHeight = destH
        });
        stream.Seek(0);

        using var ms = new MemoryStream((int)Math.Min(stream.Size, 32 * 1024 * 1024));
        await stream.AsStreamForRead().CopyToAsync(ms, ct);

        _cachedPagePngBytes = ms.ToArray();
        _cachedWidth = destW;
        _cachedHeight = destH;
        _cachedPageNum = pageNumber1Based;
        return true;
    }

    /// <summary>
    /// Crops a region of a 1-based page (PDF coordinates: origin bottom-left) to a PNG file
    /// using the single cached page render (fast and low memory).
    /// </summary>
    public async Task<bool> CropRegionToPngAsync(
        int pageNumber1Based,
        double pdfLeft,
        double pdfBottom,
        double pdfRight,
        double pdfTop,
        double pageWidthPts,
        double pageHeightPts,
        string outputPngPath,
        double dpi = 150.0,
        CancellationToken ct = default)
    {
        try
        {
            if (!await EnsurePageRenderedAsync(pageNumber1Based, dpi, ct) || _cachedPagePngBytes == null)
                return false;

            double scaleX = _cachedWidth / Math.Max(1.0, pageWidthPts);
            double scaleY = _cachedHeight / Math.Max(1.0, pageHeightPts);

            int pad = 4;
            int x = Math.Clamp((int)Math.Floor(pdfLeft * scaleX) - pad, 0, (int)_cachedWidth - 1);
            int y = Math.Clamp((int)Math.Floor((pageHeightPts - pdfTop) * scaleY) - pad, 0, (int)_cachedHeight - 1);
            int x2 = Math.Clamp((int)Math.Ceiling(pdfRight * scaleX) + pad, x + 1, (int)_cachedWidth);
            int y2 = Math.Clamp((int)Math.Ceiling((pageHeightPts - pdfBottom) * scaleY) + pad, y + 1, (int)_cachedHeight);

            uint w = (uint)(x2 - x);
            uint h = (uint)(y2 - y);
            if (w < 8 || h < 8) return false;

            using var inStream = new InMemoryRandomAccessStream();
            await inStream.WriteAsync(_cachedPagePngBytes.AsBuffer());
            inStream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(inStream);
            var transform = new BitmapTransform
            {
                Bounds = new BitmapBounds
                {
                    X = (uint)x,
                    Y = (uint)y,
                    Width = Math.Min(w, decoder.PixelWidth - (uint)x),
                    Height = Math.Min(h, decoder.PixelHeight - (uint)y)
                }
            };
            if (transform.Bounds.Width < 8 || transform.Bounds.Height < 8) return false;

            using var croppedBmp = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            using var outStream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
            encoder.SetSoftwareBitmap(croppedBmp);
            await encoder.FlushAsync();
            outStream.Seek(0);

            Directory.CreateDirectory(Path.GetDirectoryName(outputPngPath)!);
            using var fs = File.Create(outputPngPath);
            await outStream.AsStreamForRead().CopyToAsync(fs, ct);
            return true;
        }
        catch (OutOfMemoryException)
        {
            ReleaseCurrentPage();
            return false;
        }
        catch (COMException)
        {
            ReleaseCurrentPage();
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task<(string Text, List<OcrWordBox> Words, bool OcrAvailable)> RunOcrOnPageAsync(
        int pageNumber1Based,
        string languageTag,
        double dpi = 180.0,
        CancellationToken ct = default)
    {
        OcrEngine? engine = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(languageTag) && !languageTag.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                var lang = new Language(languageTag);
                if (OcrEngine.IsLanguageSupported(lang))
                    engine = OcrEngine.TryCreateFromLanguage(lang);
            }
            engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
            {
                var first = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault();
                if (first != null) engine = OcrEngine.TryCreateFromLanguage(first);
            }
        }
        catch
        {
            engine = null;
        }

        if (engine == null)
            return (string.Empty, new List<OcrWordBox>(), false);

        try
        {
            if (!await EnsurePageRenderedAsync(pageNumber1Based, dpi, ct) || _cachedPagePngBytes == null)
                return (string.Empty, new List<OcrWordBox>(), true);

            using var inStream = new InMemoryRandomAccessStream();
            await inStream.WriteAsync(_cachedPagePngBytes.AsBuffer());
            inStream.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(inStream);
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

            ct.ThrowIfCancellationRequested();
            var ocrResult = await engine.RecognizeAsync(softwareBitmap);

            var words = new List<OcrWordBox>();
            var lines = new List<string>();
            double scale = dpi / 72.0;
            foreach (var line in ocrResult.Lines)
            {
                lines.Add(line.Text);
                foreach (var w in line.Words)
                {
                    words.Add(new OcrWordBox
                    {
                        Text = w.Text,
                        Left = w.BoundingRect.X / scale,
                        Top = w.BoundingRect.Y / scale,
                        Width = w.BoundingRect.Width / scale,
                        Height = w.BoundingRect.Height / scale
                    });
                }
            }

            return (string.Join(Environment.NewLine, lines), words, true);
        }
        catch (OutOfMemoryException)
        {
            ReleaseCurrentPage();
            return (string.Empty, new List<OcrWordBox>(), true);
        }
        catch (COMException)
        {
            ReleaseCurrentPage();
            return (string.Empty, new List<OcrWordBox>(), true);
        }
    }

    public void Dispose()
    {
        ReleaseCurrentPage();
        _pdfDoc = null;
    }
}
