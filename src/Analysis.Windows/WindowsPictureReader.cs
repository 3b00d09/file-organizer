using System.Text;
using FileOrganizer.Core;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace FileOrganizer.Analysis.Windows;

/// <summary>Uses the text reader built into Windows, and the picture model if it is installed. Both work offline.</summary>
public sealed class WindowsPictureReader : IPictureReader
{
    private const uint MinSide = 32; // smaller pictures are icons, with too little to go on
    private const uint MaxSide = 3000;
    private const uint PageWidth = 1700; // about 200 dots per inch on A4
    private const uint MaxPages = 4;

    private WindowsPictureReader() { }

    /// <summary>Null if this PC has no language installed for reading text.</summary>
    public static WindowsPictureReader? TryCreate() =>
        OcrEngine.TryCreateFromUserProfileLanguages() is null ? null : new();

    /// <summary>False if the picture model is missing or can't start, so pictures are only sorted by their text and type.</summary>
    public static bool CanRecognize => PictureModel.TryGet() is not null;

    public PictureContents? ReadPicture(Stream picture) => OrNull(async () =>
    {
        var decoder = await BitmapDecoder.CreateAsync(picture.AsRandomAccessStream());
        var (text, lines, cover) = await Read(decoder);
        var pixels = await Shrink(decoder);
        var layout = new PictureLayout((int)decoder.PixelWidth, (int)decoder.PixelHeight, lines, cover, Contrast(pixels));
        if (PictureModel.TryGet() is not { } model || Math.Min(decoder.PixelWidth, decoder.PixelHeight) < MinSide)
            return new PictureContents(text, null, null, layout);
        var (guess, look) = model.See(pixels);
        return new PictureContents(text, guess, look, layout);
    });

    public string? ReadScannedPdf(Stream pdf) => OrNull(async () =>
    {
        var document = await PdfDocument.LoadFromStreamAsync(pdf.AsRandomAccessStream());
        var text = new StringBuilder();
        for (uint i = 0; i < Math.Min(document.PageCount, MaxPages); i++)
        {
            using var page = document.GetPage(i);
            using var image = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(image, new PdfPageRenderOptions { DestinationWidth = PageWidth });
            text.AppendLine((await Read(await BitmapDecoder.CreateAsync(image))).Text);
        }
        return text.ToString();
    });

    private static async Task<byte[]> Shrink(BitmapDecoder decoder)
    {
        var transform = new BitmapTransform { ScaledWidth = PictureModel.Side, ScaledHeight = PictureModel.Side, InterpolationMode = BitmapInterpolationMode.Fant };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Ignore,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        return pixels.DetachPixelData();
    }

    // How much the brightness varies across the picture. 0 is one plain colour.
    private static double Contrast(byte[] pixels)
    {
        double sum = 0, squares = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var light = 0.3 * pixels[i] + 0.6 * pixels[i + 1] + 0.1 * pixels[i + 2];
            sum += light;
            squares += light * light;
        }
        var count = pixels.Length / 4;
        return Math.Sqrt(Math.Max(0, squares / count - sum / count * (sum / count)));
    }

    private static async Task<(string Text, int Lines, double Cover)> Read(BitmapDecoder decoder)
    {
        var scale = Math.Min(1, (double)MaxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        // One shared engine aborts most pictures when several are read at once, so each picture gets its own.
        var result = await OcrEngine.TryCreateFromUserProfileLanguages().RecognizeAsync(bitmap);
        var covered = result.Lines.Sum(l =>
        {
            var box = l.Words[0].BoundingRect;
            foreach (var word in l.Words.Skip(1)) box.Union(word.BoundingRect);
            return box.Width * box.Height;
        });
        return (string.Join('\n', result.Lines.Select(l => l.Text)), result.Lines.Count,
            Math.Min(1, covered / ((double)bitmap.PixelWidth * bitmap.PixelHeight)));
    }

    // Damaged pictures and missing codecs give many kinds of errors. The file can still be sorted by its name.
    private static T? OrNull<T>(Func<Task<T>> read) where T : class
    {
        try
        {
            return read().GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }
}
