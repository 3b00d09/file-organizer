using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FileOrganizer.App.ViewModels;

namespace FileOrganizer.App;

public partial class MainWindow : Window, IFolderAccess
{
    public MainWindow() => InitializeComponent();

    public async Task<string?> PickFolder(string start)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder to organize",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(start),
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    public async Task OpenFolder(string folder) => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));

    // Closing the window stops any work. If a move is cut off, the next start checks where that file really is.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        (DataContext as MainViewModel)?.StopWork();
        base.OnClosing(e);
    }
}
