using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FileOrganizer.Analysis.Windows;
using FileOrganizer.Engine;

namespace FileOrganizer.App.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public HomeViewModel(MainViewModel main, string folder)
    {
        _main = main;
        Folder = folder;
        Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderName))]
    public partial string Folder { get; set; }

    [ObservableProperty] public partial string FileCount { get; set; } = "";
    [ObservableProperty] public partial string? Note { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConservative), nameof(IsBalanced), nameof(IsAggressive), nameof(ModeHint))]
    public partial Mode Mode { get; set; } = Mode.Balanced;

    public string FolderName => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder)) is { Length: > 0 } name ? name : Folder;

    public bool IsConservative { get => Mode == Mode.Conservative; set { if (value) Mode = Mode.Conservative; } }
    public bool IsBalanced { get => Mode == Mode.Balanced; set { if (value) Mode = Mode.Balanced; } }
    public bool IsAggressive { get => Mode == Mode.Aggressive; set { if (value) Mode = Mode.Aggressive; } }

    public string ModeHint => Mode switch
    {
        Mode.Conservative => "Only moves files it's very sure about.",
        Mode.Balanced => "Uses a broader folder when it's unsure of the specific one.",
        _ => "Moves almost everything, using its best guess.",
    };

    /// <summary>Counts the files again and checks that the folder can be organized.</summary>
    public void Refresh()
    {
        (Error, Note, FileCount) = (null, null, "");
        try
        {
            AppData.CheckSafeToOrganize(Folder);
            var count = Plan.LooseFiles(Folder, out _).Count;
            FileCount = count switch { 0 => "No loose files to sort", 1 => "1 loose file", _ => $"{count:N0} loose files" };
            if (AppData.IsSyncedByOneDrive(Folder)) Note = "OneDrive syncs this folder, so moves will also show up on your other devices.";
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }

    /// <summary>Shown only when the picture model is missing or can't start on this PC.</summary>
    public string? PictureNote { get; } = WindowsPictureReader.CanRecognize
        ? null : "Recognizing pictures isn't available on this PC, so they are only sorted by their text and type.";

    [RelayCommand]
    private async Task ChangeFolder()
    {
        if (await _main.PickFolder(Folder) is not { } picked) return;
        Folder = Path.TrimEndingDirectorySeparator(picked);
        Refresh();
    }

    [RelayCommand]
    private Task Organize() => _main.Organize(Folder, Mode);

    [RelayCommand]
    private Task Preview() => _main.Preview(Folder, Mode);
}
