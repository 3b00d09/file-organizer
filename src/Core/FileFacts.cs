namespace FileOrganizer.Core;

public enum FileKind
{
    Document, Code, Installer, Program, Archive, Screenshot, Photo, Image, Video, Audio, Model3D, Font, Unknown
}

/// <summary>What was learned about one file. Text stays in memory and is never written to reports.</summary>
public sealed record FileFacts(string Name, FileKind Kind, string Text = "")
{
    /// <summary>Why the file could not be read, or null if it was read normally.</summary>
    public string? Problem { get; init; }

    /// <summary>True if the text was read from a picture or scan, so single letters and digits may be wrong.</summary>
    public bool FromPicture { get; init; }

    /// <summary>What a picture seems to show, or null if nothing stands out.</summary>
    public PictureGuess? Guess { get; init; }

    /// <summary>How the picture model sees a picture, or null if it wasn't used.</summary>
    public PictureLook? Look { get; init; }

    /// <summary>The size of a picture and how much of it is text, or null if it wasn't measured.</summary>
    public PictureLayout? Layout { get; init; }

    /// <summary>For code files, the language name.</summary>
    public string? Language { get; init; }
}
