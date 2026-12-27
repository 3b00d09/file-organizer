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

    /// <summary>For code files, the language name.</summary>
    public string? Language { get; init; }
}
