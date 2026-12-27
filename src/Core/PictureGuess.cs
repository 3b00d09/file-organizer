namespace FileOrganizer.Core;

/// <summary>What the picture model thinks a picture shows, from 0 to 1. It is a guess, so clear text always wins.</summary>
public sealed record PictureGuess(string Label, double Certainty)
{
    /// <summary>Things people take photos of, which go inside Photos.</summary>
    private static readonly Dictionary<string, string> PhotoSubjects = new()
    {
        ["People"] = "a photo of people", ["Food"] = "a photo of food", ["Pets"] = "a photo of a pet", ["Places"] = "a photo of a place",
    };

    /// <summary>Pictures people save for themselves, which get their own folder.</summary>
    private static readonly Dictionary<string, string> Saved = new()
    {
        ["Wallpapers"] = "a wallpaper", ["Memes"] = "a meme", ["Art"] = "a drawing", ["Logos"] = "a logo",
    };

    /// <summary>Things seen on a screen, which go inside Screenshots.</summary>
    private static readonly Dictionary<string, string> OnScreen = new()
    {
        ["Games"] = "a game", ["Twitter"] = "a tweet", ["Chats"] = "a chat", ["YouTube"] = "a YouTube video", ["Code"] = "code",
        ["Errors"] = "an error message", ["Documents"] = "a document", ["Maths"] = "maths", ["Shopping"] = "an online shop",
        ["Tables"] = "a table or chart", ["Maps"] = "a map", ["Film"] = "a film or TV show",
    };

    public static IEnumerable<string> FolderNames => PhotoSubjects.Keys.Concat(Saved.Keys).Concat(OnScreen.Keys);

    public string Reason => $"it looks like {PhotoSubjects.GetValueOrDefault(Label) ?? Saved.GetValueOrDefault(Label) ?? OnScreen.GetValueOrDefault(Label) ?? Label}";

    /// <summary>60% sure is enough for Balanced, 90% for Conservative, and 40% for Aggressive.</summary>
    public int Score => (int)Math.Clamp(Certainty < 0.6 ? 65 + (Certainty - 0.4) * 75 : 80 + (Certainty - 0.6) * 100 / 3, 0, 93);

    /// <summary>The folder for this kind of file, or null if the guess doesn't fit it.</summary>
    public IReadOnlyList<string>? Folder(FileKind kind) => kind switch
    {
        FileKind.Screenshot => ["Screenshots", Label],
        FileKind.Photo => PhotoSubjects.ContainsKey(Label) ? ["Photos", Label] : null,
        FileKind.Image when PhotoSubjects.ContainsKey(Label) => ["Photos", Label],
        FileKind.Image when Saved.ContainsKey(Label) => [Label],
        FileKind.Image => ["Screenshots", Label],
        _ => null,
    };
}
