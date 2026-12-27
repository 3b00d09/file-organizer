using FileOrganizer.Analysis;
using FileOrganizer.Analysis.Windows;
using FileOrganizer.Core;
using FileOrganizer.Engine;
using SkiaSharp;

namespace FileOrganizer.Tests;

/// <summary>Reads pictures that the tests draw themselves, in a temporary folder.</summary>
public sealed class PictureTests : IDisposable
{
    private static readonly WindowsPictureReader Real = WindowsPictureReader.TryCreate()!;
    private static readonly IPictureReader Reader = new TextOnly();
    private readonly string _root = Directory.CreateTempSubdirectory("organizer-pictures-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static SKBitmap Draw(params string[] lines)
    {
        var picture = new SKBitmap(1200, 900);
        using var canvas = new SKCanvas(picture);
        canvas.Clear(SKColors.White);
        using var font = new SKFont(SKTypeface.FromFamilyName("Segoe UI"), 40);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        for (var i = 0; i < lines.Length; i++) canvas.DrawText(lines[i], 60, 100 + i * 70, font, ink);
        return picture;
    }

    private void Picture(string name, params string[] lines)
    {
        using var picture = Draw(lines);
        using var file = File.Create(Path.Combine(_root, name));
        picture.Encode(file, name.EndsWith(".png") ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 90);
    }

    private void ScannedPdf(string name, params string[] lines)
    {
        using var picture = Draw(lines);
        using var file = File.Create(Path.Combine(_root, name));
        using var pdf = SKDocument.CreatePdf(file);
        pdf.BeginPage(600, 450).DrawBitmap(picture, new SKRect(0, 0, 600, 450));
        pdf.EndPage();
        pdf.Close();
    }

    private string Place(string name, bool read = true)
    {
        var item = Plan.Create(_root, Mode.Balanced, [], read ? Reader : null).Items.Single(i => i.Name == name);
        return item.Outcome == Outcome.Sorted ? string.Join('/', item.Target) : item.Outcome.ToString();
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("IMG_1234.jpg")]
    [InlineData("Screenshot 1.png")]
    public void Pictures_of_text_are_sorted_by_what_they_say(string name)
    {
        Picture(name, "Acme Shop", "RECEIPT", "Order total 12.00", "Thank you for your purchase");
        Assert.Equal("Finance/Receipts", Place(name));
        Assert.NotEqual("Finance/Receipts", Place(name, read: false));
    }

    [Theory]
    [InlineData("Twitter", "Robin Example @robin_example", "Sourdough is ready", "12 Reposts  3 Quotes  40 Likes", "Post your reply")]
    [InlineData("YouTube", "How to bake bread", "Example Kitchen  1.2K subscribers", "Subscribe", "300 views")]
    [InlineData("Discord", "Find or start a conversation", "Direct Messages", "Robin Example")]
    [InlineData("Shopping", "Rolling pin", "In stock", "Add to basket", "Free delivery")]
    [InlineData("Twitter", "Robin Example @robin_example - 5h", "Sourdough is ready")]
    [InlineData("YouTube", "How to bake bread", "12K views - 3 days ago")]
    [InlineData("Reddit", "r/baking", "u/robin_example", "My first loaf")]
    [InlineData("Chats", "Robin Example Today at 12:34", "See you at the bakery")]
    [InlineData("Games", "GAME OVER", "Main menu", "Leaderboard")]
    public void Screenshots_are_grouped_by_where_they_come_from(string expected, params string[] lines)
    {
        Picture("Screenshot 1.png", lines);
        Picture("a.png", lines);
        Assert.Equal("Screenshots/" + expected, Place("Screenshot 1.png"));
        Assert.Equal("Screenshots/" + expected, Place("a.png"));
    }

    [Fact]
    public void One_word_is_not_enough_to_name_the_source()
    {
        Picture("Screenshot 1.png", "I watched it on YouTube");
        Picture("Screenshot 2.png", "Write to robin@example.com 5 times");
        Assert.Equal("Screenshots", Place("Screenshot 1.png"));
        Assert.Equal("Screenshots", Place("Screenshot 2.png"));
    }

    [Fact]
    public void A_folder_called_Screenshots_does_not_get_another_one_inside()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "Screenshots")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "discord"));
        Picture("Screenshots/Screenshot 1.png", "Hello there");
        Picture("Screenshots/Screenshot 2.png", "Post your reply", "12 Reposts");
        Picture("Screenshots/Screenshot 3.png", "Find or start a conversation", "Direct Messages");
        var items = Plan.Create(folder, Mode.Balanced, [], Reader).Items;
        Assert.Equal(Outcome.Settled, items[0].Outcome);
        Assert.Equal(["Twitter"], items[1].Target);
        Assert.Equal(["discord"], items[2].Target);
        Assert.Equal(2, Plan.Create(folder, Mode.Balanced, [], Reader).Moves.Count());
    }

    /// <summary>Reads text for real but skips the picture model, so results don't depend on it being installed.</summary>
    private sealed class TextOnly : IPictureReader
    {
        public PictureContents? ReadPicture(Stream picture) => Real.ReadPicture(picture) is { } seen ? seen with { Guess = null } : null;
        public string? ReadScannedPdf(Stream pdf) => Real.ReadScannedPdf(pdf);
    }

    /// <summary>Stands in for the picture model, which isn't in Git.</summary>
    private sealed class Pretend(string label, double certainty, string text = "") : IPictureReader
    {
        public PictureContents ReadPicture(Stream picture) => new(text, new(label, certainty));
        public string ReadScannedPdf(Stream pdf) => "";
    }

    [Theory]
    [InlineData("Screenshot 1.png", "Maths", 0.9, Mode.Conservative, "Screenshots/Maths")]
    [InlineData("Screenshot 1.png", "Wallpapers", 0.7, Mode.Balanced, "Screenshots/Wallpapers")]
    [InlineData("Screenshot 1.png", "Wallpapers", 0.7, Mode.Conservative, "Screenshots")]
    [InlineData("Screenshot 1.png", "Games", 0.5, Mode.Balanced, "Screenshots")]
    [InlineData("Screenshot 1.png", "Games", 0.5, Mode.Aggressive, "Screenshots/Games")]
    [InlineData("IMG_1234.jpg", "Food", 0.7, Mode.Balanced, "Photos/Food")]
    [InlineData("IMG_1234.jpg", "Twitter", 0.9, Mode.Balanced, "Photos")]
    [InlineData("a.png", "Wallpapers", 0.7, Mode.Balanced, "Wallpapers")]
    [InlineData("a.png", "Pets", 0.7, Mode.Balanced, "Photos/Pets")]
    [InlineData("a.png", "Pets", 0.5, Mode.Balanced, "Unsure")]
    public void Pictures_are_sorted_by_what_they_show(string name, string label, double certainty, Mode mode, string expected)
    {
        Picture(name);
        var item = Plan.Create(_root, mode, [], new Pretend(label, certainty)).Items.Single();
        Assert.Equal(expected, item.Outcome == Outcome.Sorted ? string.Join('/', item.Target) : item.Outcome.ToString());
    }

    [Theory]
    [InlineData("RECEIPT. Order total 12.00. Thank you for your purchase", "Finance/Receipts")]
    [InlineData("Add to basket. In stock. Free delivery", "Screenshots/Shopping")]
    public void Clear_text_wins_over_the_look_of_a_picture(string text, string expected)
    {
        Picture("Screenshot 1.png");
        var item = Plan.Create(_root, Mode.Balanced, [], new Pretend("Code", 0.99, text)).Items.Single();
        Assert.Equal(expected, string.Join('/', item.Target));
    }

    [Fact]
    public void Passwords_stay_put_whatever_the_picture_looks_like()
    {
        Picture("Screenshot 1.png");
        Assert.Equal(Outcome.Private, Plan.Create(_root, Mode.Aggressive, [], new Pretend("Chats", 0.99, "Password: hunter2-example")).Items.Single().Outcome);
    }

    [Fact]
    public void The_real_model_recognizes_maths_but_not_a_blank_picture()
    {
        if (!WindowsPictureReader.CanRecognize) return; // see tools/get-model.ps1
        PictureGuess? Look(params string[] lines)
        {
            using var picture = Draw(lines);
            using var stream = new MemoryStream();
            picture.Encode(stream, SKEncodedImageFormat.Png, 90);
            stream.Position = 0;
            return Real.ReadPicture(stream)!.Guess;
        }
        Assert.Equal("Maths", Look("f(x) = x² + 3x − 4", "∫ x² dx = x³/3 + C", "∑ 1/n² = π²/6", "x = (−b ± √(b² − 4ac)) / 2a")?.Label);
        Assert.Null(Look());
    }

    [Fact]
    public void Scanned_pdfs_are_read()
    {
        ScannedPdf("scan.pdf", "Acme Ltd", "Invoice number 42", "Bill to: Robin Example", "Amount due 10.00", "Subtotal 10.00");
        Assert.Equal("Finance/Invoices", Place("scan.pdf"));
        Assert.Equal("Unreadable", Place("scan.pdf", read: false));
    }

    [Fact]
    public void Pictures_without_text_fall_back_to_their_type()
    {
        Picture("IMG_1234.jpg");
        Picture("Screenshot 1.png");
        Picture("a.png");
        ScannedPdf("scan.pdf");
        Assert.Equal("Photos", Place("IMG_1234.jpg"));
        Assert.Equal("Screenshots/Blank or Tiny", Place("Screenshot 1.png")); // a plain white picture
        Assert.Equal("Unsure", Place("a.png"));
        Assert.Equal("Unreadable", Place("scan.pdf"));
    }

    [Fact]
    public void Pictures_of_passwords_stay_put()
    {
        Picture("Screenshot 1.png", "Example site", "Password: hunter2-example");
        Picture("Screenshot 2.png", "Your recovery codes are below", "Keep them safe");
        Assert.Equal("Private", Place("Screenshot 1.png"));
        Assert.Equal("Private", Place("Screenshot 2.png"));
    }

    [Fact]
    public void Damaged_pictures_do_not_stop_the_run()
    {
        File.WriteAllBytes(Path.Combine(_root, "Screenshot 1.png"), [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
        File.Copy(Path.Combine(_root, "Screenshot 1.png"), Path.Combine(_root, "a.png"));
        Assert.Equal("Screenshots", Place("Screenshot 1.png"));
        Assert.Equal("Unreadable", Place("a.png"));
    }

    [Fact]
    public void Many_pictures_read_at_once_are_all_read()
    {
        for (var i = 0; i < 60; i++) Picture($"{i}.png", $"Example {i}", "RECEIPT", "Order total 12.00", "Thank you for your purchase");
        var items = Plan.Create(_root, Mode.Balanced, [], Reader).Items;
        Assert.Equal(60, items.Count);
        Assert.All(items, i => Assert.Equal(["Finance", "Receipts"], i.Target));
    }

    [Fact]
    public void Courses_are_not_learned_from_pictures()
    {
        Picture("a.png", "Baking 7Z (BAKING9876)", "Lecture, tutorial, semester, coursework");
        Picture("b.png", "Baking 7Z (BAKING9876)", "Lecture, tutorial, semester, coursework");
        Assert.Empty(Plan.Create(_root, Mode.Balanced, [], Reader).Courses);
        Assert.Equal("University", Place("a.png"));
    }
}
