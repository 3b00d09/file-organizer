using FileOrganizer.Core;

namespace FileOrganizer.Tests;

/// <summary>Uses made-up numbers in place of what the picture model would see.</summary>
public class SimilarPictureTests
{
    // Two pictures made with the angles a and b are as alike as the cosine of the difference.
    private static PictureLook Look(double angle, string label, double share = 0.3) =>
        new([(float)Math.Cos(angle), (float)Math.Sin(angle)], new Dictionary<string, double> { [label] = share });

    private static FileFacts Known(int number, string label, double angle = 0) =>
        new($"Screenshot {number}.png", FileKind.Screenshot) { Guess = new(label, 0.9), Look = Look(angle, label) };

    private static FileFacts Unknown(string label, double angle, string text = "", double share = 0.3) =>
        new("Screenshot 99.png", FileKind.Screenshot, text) { Look = Look(angle, label, share) };

    private static string PlaceLast(int threshold, params FileFacts[] files)
    {
        var (outcome, path, _) = new Sorter(CourseCatalog.Empty).SuggestAll(files)[^1].Decide(threshold);
        return outcome == Outcome.Sorted ? string.Join('/', path) : outcome.ToString();
    }

    [Theory]
    [InlineData(0.1, 80, "Screenshots/Games")]
    [InlineData(0.1, 90, "Screenshots")] // never for Conservative
    [InlineData(1.2, 80, "Screenshots")] // not alike
    [InlineData(1.2, 65, "Screenshots")]
    public void An_unsure_picture_goes_with_pictures_like_it(double angle, int threshold, string expected) =>
        Assert.Equal(expected, PlaceLast(threshold, Known(1, "Games"), Known(2, "Games"), Known(3, "Games"), Unknown("Games", angle)));

    [Fact]
    public void Two_similar_pictures_are_not_enough() =>
        Assert.Equal("Screenshots", PlaceLast(80, Known(1, "Games"), Known(2, "Games"), Known(3, "Chats"), Unknown("Games", 0.1)));

    [Fact]
    public void Placed_pictures_do_not_pull_in_others()
    {
        // The last picture is only like the fourth, which was itself placed by likeness.
        var files = new[] { Known(1, "Games"), Known(2, "Games"), Known(3, "Games"), Unknown("Games", 0.5), Unknown("Games", 1.0) };
        Assert.Equal("Screenshots", PlaceLast(80, files));
    }

    [Fact]
    public void Its_own_text_wins() =>
        Assert.Equal("Screenshots/Shopping", PlaceLast(80, Known(1, "Games"), Known(2, "Games"), Known(3, "Games"),
            Unknown("Games", 0, "Add to basket. In stock. Free delivery")));

    [Theory]
    [InlineData("a long line of ordinary words without anything special", "Screenshots")]
    [InlineData("a long line of ordinary words, then x = 4", "Screenshots/Maths")]
    [InlineData("", "Screenshots/Maths")] // too little text to tell
    public void Maths_needs_support_from_the_text(string text, string expected) =>
        Assert.Equal(expected, PlaceLast(80, Known(1, "Maths"), Known(2, "Maths"), Known(3, "Maths"), Unknown("Maths", 0, text)));

    [Theory]
    [InlineData("Page 3, solve x + 2 = 5", "University/Mathematics")]
    [InlineData("Page 3 of the notes", "University")]
    public void Pictures_like_study_pages_still_get_their_own_subject(string text, string expected)
    {
        FileFacts Page(int n) => new($"Screenshot {n}.png", FileKind.Screenshot, "Moodle quiz about the semester lectures.") { Look = Look(0, "Maths", 0.1) };
        Assert.Equal(expected, PlaceLast(80, Page(1), Page(2), Page(3), Unknown("Maths", 0, text, 0.1)));
    }

    [Fact]
    public void Passwords_stay_put_and_are_never_an_example()
    {
        var secret = Unknown("Chats", 0, "Password: hunter2-example");
        Assert.Equal("Private", PlaceLast(65, Known(1, "Chats"), Known(2, "Chats"), Known(3, "Chats"), secret));
        Assert.Equal("Screenshots", PlaceLast(80, Known(1, "Chats"), Known(2, "Chats"),
            Known(3, "Chats") with { Text = "Password: hunter2-example" }, Unknown("Chats", 0)));
    }

    [Theory]
    [InlineData("Code", 0.9, "a long line of ordinary words without anything special", "Code", 0.5)] // looks like code, but isn't
    [InlineData("Code", 0.9, "const total = items.length; return total;", "Code", 0.9)]
    [InlineData("Maths", 0.45, "solve x + 2 = 5", "Maths", 0.65)] // the text confirms it
    public void Text_checks_the_guess(string label, double certainty, string text, string expected, double expectedCertainty) =>
        Assert.Equal(new PictureGuess(expected, expectedCertainty), PictureClues.Check(new(label, certainty), Look(0, label, certainty), text));
}
