namespace FileOrganizer.Core;

/// <summary>Plain facts about a picture that need no guessing.</summary>
/// <param name="TextCover">How much of the picture is covered by lines of text, from 0 to 1.</param>
/// <param name="Contrast">How much the brightness varies. 0 is one plain colour.</param>
public sealed record PictureLayout(int Width, int Height, int Lines, double TextCover, double Contrast);
