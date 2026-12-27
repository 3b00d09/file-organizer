using FileOrganizer.Analysis.Windows;
using FileOrganizer.Core;
using SkiaSharp;

namespace FileOrganizer.Tests;

/// <summary>Uses made-up text and pictures.</summary>
public class PlainGroupTests
{
    private const string Words = "some ordinary words without a clear subject";

    private static string Place(FileFacts file, int threshold = 80)
    {
        var (outcome, path, _) = new Sorter(CourseCatalog.Empty).SuggestAll([file])[0].Decide(threshold);
        return outcome == Outcome.Sorted ? string.Join('/', path) : outcome.ToString();
    }

    private static FileFacts Shot(string text, PictureLayout layout) => new("Screenshot 1.png", FileKind.Screenshot, text) { Layout = layout };

    [Theory]
    [InlineData(Words, 400, 60, 1, 0.4, 30, "Screenshots/Short Text")]
    [InlineData(Words, 400, 300, 9, 0.2, 30, "Screenshots/Text")]
    [InlineData(Words, 400, 300, 9, 0.05, 30, "Screenshots")] // a picture with a few words in it
    [InlineData("", 400, 300, 0, 0, 40, "Screenshots")] // a picture without text
    [InlineData("", 400, 300, 0, 0, 1, "Screenshots/Blank or Tiny")]
    [InlineData("", 300, 12, 0, 0, 40, "Screenshots/Blank or Tiny")]
    [InlineData("www.example.com. Sign in. Read more", 900, 600, 12, 0.05, 40, "Screenshots/Web Pages")]
    [InlineData("Have a look at example.com later", 400, 60, 1, 0.4, 30, "Screenshots/Short Text")] // one address isn't a web page
    public void Screenshots_without_a_subject_go_by_plain_facts(string text, int width, int height, int lines, double cover, double contrast, string expected) =>
        Assert.Equal(expected, Place(Shot(text, new(width, height, lines, cover, contrast))));

    [Fact]
    public void Anything_more_specific_wins()
    {
        var page = new PictureLayout(400, 300, 9, 0.4, 30);
        Assert.Equal("Screenshots/Shopping", Place(Shot("Add to basket. In stock. Free delivery", page)));
        Assert.Equal("Screenshots/Maths", Place(Shot(Words, page) with { Guess = new("Maths", 0.8) }));
        // A weak guess is enough for Aggressive only.
        var weak = Shot(Words, page) with { Guess = new("Maths", 0.5) };
        Assert.Equal("Screenshots/Text", Place(weak));
        Assert.Equal("Screenshots/Maths", Place(weak, 65));
    }

    [Fact]
    public void Conservative_and_other_kinds_of_files_are_left_out()
    {
        var page = new PictureLayout(400, 300, 9, 0.4, 30);
        Assert.Equal("Screenshots", Place(Shot(Words, page), 90));
        Assert.Equal("Photos", Place(new FileFacts("IMG_1234.jpg", FileKind.Photo, Words) { Layout = page }));
        Assert.Equal("Private", Place(Shot("Password: hunter2-example", page)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(6, 6)]
    public void The_reader_measures_the_text_in_a_picture(int lines, int expectedLines)
    {
        using var bitmap = new SKBitmap(600, 300);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont(SKTypeface.FromFamilyName("Arial"), 28);
        canvas.Clear(SKColors.White);
        for (var i = 0; i < lines; i++) canvas.DrawText("an ordinary line of words here", 20, 40 + i * 46, font, paint);
        canvas.Flush();
        using var stream = new MemoryStream();
        bitmap.Encode(stream, SKEncodedImageFormat.Png, 90);
        stream.Position = 0;

        var layout = WindowsPictureReader.TryCreate()!.ReadPicture(stream)!.Layout!;
        Assert.Equal((600, 300, expectedLines), (layout.Width, layout.Height, layout.Lines));
        if (lines == 0) Assert.True(layout is { TextCover: 0, Contrast: < 1 });
        else Assert.InRange(layout.TextCover, 0.03 * lines, 0.1 * lines);
    }
}
