using FileOrganizer.Core;

namespace FileOrganizer.Analysis;

/// <summary>The text in a picture, which may be empty, and what it seems to show.</summary>
public sealed record PictureContents(string Text, PictureGuess? Guess, PictureLook? Look = null, PictureLayout? Layout = null);

/// <summary>Looks at pictures and scans. Each system has its own version. Nothing leaves the machine.
/// Several files may be read at the same time.</summary>
public interface IPictureReader
{
    /// <summary>Null if the picture couldn't be read.</summary>
    PictureContents? ReadPicture(Stream picture);

    /// <summary>Text on the first pages of a scanned PDF. Empty if there is none, and null if it couldn't be read.</summary>
    string? ReadScannedPdf(Stream pdf);
}
