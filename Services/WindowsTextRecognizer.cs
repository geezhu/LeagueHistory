using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace League.Services;

/// <summary>
/// Windows' own text recognition in Simplified Chinese. The recognizer comes with Windows' Chinese language features,
/// not with this program, so it may be missing on a system without them.
/// </summary>
public sealed class WindowsTextRecognizer : ITextRecognizer
{
    private readonly OcrEngine _engine;

    private WindowsTextRecognizer(OcrEngine engine) => _engine = engine;

    /// <summary>Null when Windows has no Simplified Chinese recognizer installed.</summary>
    public static WindowsTextRecognizer? TryCreate()
    {
        var language = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(language =>
            language.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase)
        );
        var engine = language == null ? null : OcrEngine.TryCreateFromLanguage(language);
        return engine == null ? null : new WindowsTextRecognizer(engine);
    }

    public async Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token)
    {
        using var bitmap = ToSoftwareBitmap(image);
        var result = await _engine.RecognizeAsync(bitmap).AsTask(token);
        return result.Lines.Where(line => line.Words.Count > 0).Select(Line).ToArray();
    }

    // Chinese comes back one word per character with spaces between; the line's bounds are the union of its words.
    private static RecognizedLine Line(OcrLine line)
    {
        var words = line.Words.Select(word => word.BoundingRect).ToArray();
        return new(
            string.Concat(line.Words.Select(word => word.Text)),
            Rectangle.FromLTRB(
                (int)Math.Floor(words.Min(word => word.X)),
                (int)Math.Floor(words.Min(word => word.Y)),
                (int)Math.Ceiling(words.Max(word => word.X + word.Width)),
                (int)Math.Ceiling(words.Max(word => word.Y + word.Height))
            )
        );
    }

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap image)
    {
        var data = image.LockBits(
            new Rectangle(Point.Empty, image.Size),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb
        );
        try
        {
            // Rows are copied one at a time because a locked bitmap's stride may be wider than its pixels.
            int rowBytes = image.Width * 4;
            var pixels = new byte[rowBytes * image.Height];
            for (int y = 0; y < image.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * rowBytes, rowBytes);
            }

            return SoftwareBitmap.CreateCopyFromBuffer(
                pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                image.Width,
                image.Height
            );
        }
        finally
        {
            image.UnlockBits(data);
        }
    }
}
